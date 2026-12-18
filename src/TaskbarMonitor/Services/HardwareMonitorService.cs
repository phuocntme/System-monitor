using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using TaskbarMonitor.Core.Logic;
using TaskbarMonitor.Core.Models;
using TaskbarMonitor.Native;
using BatteryChargeStatus = TaskbarMonitor.Core.Models.BatteryChargeStatus;

namespace TaskbarMonitor.Services;

internal sealed class HardwareMonitorService : IDisposable
{
    private readonly object _sync = new();
    private readonly NetworkSpeedTracker _networkTracker = new();
    private readonly GpuPowerTracker _gpuPowerTracker = new();
    private readonly Dictionary<string, double> _gpuEnforcedPowerLimits = new(StringComparer.Ordinal);
    private string? _lastSelectedGpuId;
    private readonly Stopwatch _networkWatch = Stopwatch.StartNew();
    private readonly Stopwatch _extendedWatch = Stopwatch.StartNew();
    private readonly Stopwatch _volumeWatch = Stopwatch.StartNew();

    private Computer? _computer;
    private IHardware? _cpuHardware;
    private readonly List<IHardware> _gpuHardwareList = [];
    private readonly List<IHardware> _storageHardwareList = [];
    private readonly List<IHardware> _batteryHardwareList = [];
    private readonly List<IHardware> _fanContainerHardwareList = [];

    private List<DeviceOption> _gpuOptions = [];
    private List<DeviceOption> _networkOptions = [];

    private readonly HashSet<string> _seenActiveFanIds = new(StringComparer.Ordinal);
    private IReadOnlyList<StorageDriveInfo> _cachedDrives = [];
    private IReadOnlyList<LogicalVolumeInfo> _cachedVolumes = [];
    private BatteryInfo? _cachedBattery;
    private IReadOnlyList<FanInfo> _cachedFans = [];
    private bool _hasExtendedSample;
    private bool _hasVolumeSample;

    private bool? _lenovoOtherMethodSupported;
    private bool? _lenovoFanMethodSupported;
    private bool? _lenovoGameZoneSupported;
    private bool? _cimFanSupported;
    private bool? _wmiBatterySupported;

    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;
    private bool _hasPrevSystemTimes;
    private bool _disposed;

    public HardwareMonitorService()
    {
        InitializeComputer();
        PrimeCpuSystemTimes();
    }

    public IReadOnlyList<DeviceOption> GetGpuOptions()
    {
        lock (_sync)
        {
            return _gpuOptions.ToArray();
        }
    }

    public IReadOnlyList<DeviceOption> GetNetworkOptions()
    {
        lock (_sync)
        {
            return _networkOptions.ToArray();
        }
    }

    public void RefreshHardware()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _seenActiveFanIds.Clear();
            _gpuPowerTracker.Reset();
            _lastSelectedGpuId = null;
            _hasExtendedSample = false;
            _hasVolumeSample = false;
            _lenovoOtherMethodSupported = null;
            _lenovoFanMethodSupported = null;
            _lenovoGameZoneSupported = null;
            _cimFanSupported = null;
            _wmiBatterySupported = null;

            CloseComputer();
            InitializeComputer();
        }
    }

    public HardwareSnapshot Sample(AppSettings settings, bool forceExtended = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            if (_disposed)
            {
                return HardwareSnapshot.Empty;
            }

            bool pawnIoInstalled = CheckPawnIoInstalled();

            string cpuName = _cpuHardware?.Name ?? "CPU";
            double? cpuLoad = null;
            double? cpuTemp = null;
            double? cpuPower = null;
            double? cpuDramPower = null;
            bool cpuTempFromWmi = false;

            if (_cpuHardware is not null)
            {
                try
                {
                    UpdateHardwareTree(_cpuHardware);
                    var cpuReadings = CollectSensors(_cpuHardware);
                    cpuLoad = SensorSelector.SelectCpuLoad(cpuReadings);
                    cpuTemp = SensorSelector.SelectCpuTemperature(cpuReadings);
                    cpuPower = SensorSelector.SelectCpuPowerWatts(cpuReadings);
                    cpuDramPower = SensorSelector.SelectCpuDramPowerWatts(cpuReadings);
                }
                catch
                {
                    // Fall back to Win32 / WMI below if LHM sensor update fails.
                }
            }

            cpuLoad ??= ReadCpuUsageFallback();

            if (!cpuTemp.HasValue)
            {
                cpuTemp = ReadCpuTempWmiFallback();
                cpuTempFromWmi = cpuTemp.HasValue;
            }

            string gpuName = "GPU";
            double? gpuLoad = null;
            double? gpuTemp = null;
            double? gpuPower = null;
            double? gpuMemUsed = null;
            double? gpuMemTotal = null;
            IHardware? chosenGpuHw = null;
            bool chosenGpuIsDiscrete = false;

            if (_gpuHardwareList.Count > 0)
            {
                var candidates = new List<GpuCandidate>(_gpuHardwareList.Count);
                foreach (IHardware gpu in _gpuHardwareList)
                {
                    candidates.Add(new GpuCandidate(
                        gpu.Identifier.ToString(),
                        gpu.Name,
                        gpu.HardwareType.ToString(),
                        []));
                }

                GpuCandidate? chosen = SensorSelector.SelectGpu(candidates, settings.SelectedGpuId);
                chosenGpuHw = chosen is null
                    ? null
                    : _gpuHardwareList.FirstOrDefault(g => string.Equals(g.Identifier.ToString(), chosen.Id, StringComparison.Ordinal));

                if (chosenGpuHw is not null)
                {
                    gpuName = chosenGpuHw.Name;
                    chosenGpuIsDiscrete = SensorSelector.IsDiscreteGpu(chosenGpuHw.HardwareType.ToString(), chosenGpuHw.Name);
                    string chosenGpuId = chosenGpuHw.Identifier.ToString();
                    if (!string.Equals(_lastSelectedGpuId, chosenGpuId, StringComparison.Ordinal))
                    {
                        _gpuPowerTracker.Reset();
                        _lastSelectedGpuId = chosenGpuId;
                    }

                    double? enforcedLimitWatts = _gpuEnforcedPowerLimits.TryGetValue(chosenGpuId, out double cachedLimit)
                        ? cachedLimit
                        : null;
                    bool isLaptop = SensorSelector.IsLaptopGpuOrSystem(chosenGpuHw.Name, DetectHasBattery());
                    double fallbackMaxWatts = isLaptop ? 220.0 : 600.0;
                    double maxValidWatts = enforcedLimitWatts.HasValue
                        ? Math.Min(600.0, enforcedLimitWatts.Value * 1.35)
                        : fallbackMaxWatts;

                    try
                    {
                        UpdateHardwareTree(chosenGpuHw);
                        var gpuReadings = CollectSensors(chosenGpuHw);
                        gpuLoad = SensorSelector.SelectGpuLoad(gpuReadings);
                        gpuTemp = SensorSelector.SelectGpuTemperature(gpuReadings);
                        double? rawGpuPower = SensorSelector.SelectGpuPowerWatts(gpuReadings, maxValidWatts);
                        gpuPower = _gpuPowerTracker.Update(rawGpuPower, gpuLoad, maxValidWatts, enforcedLimitWatts);
                        (gpuMemUsed, gpuMemTotal) = SensorSelector.SelectGpuMemory(gpuReadings);
                    }
                    catch
                    {
                        // Leave unavailable GPU fields as null.
                    }
                }
                else if (_lastSelectedGpuId is not null)
                {
                    _gpuPowerTracker.Reset();
                    _lastSelectedGpuId = null;
                }
            }

            (double? ramPct, double ramUsedGb, double ramTotalGb) = ReadMemoryStatus();
            NetworkMeasurement network = SampleNetwork(settings.SelectedNetworkAdapterId);

            bool shouldRefreshExtended = !_hasExtendedSample ||
                                         forceExtended ||
                                         _extendedWatch.Elapsed >= TimeSpan.FromSeconds(5);

            if (shouldRefreshExtended)
            {
                _extendedWatch.Restart();
                _hasExtendedSample = true;

                _cachedDrives = SampleStorageDrives();
                if (!_hasVolumeSample || _volumeWatch.Elapsed >= TimeSpan.FromSeconds(30))
                {
                    _volumeWatch.Restart();
                    _hasVolumeSample = true;
                    _cachedVolumes = SampleLogicalVolumes();
                }

                _cachedBattery = SampleBattery();
                _cachedFans = SampleFans(chosenGpuHw);
            }
            else if (settings.ShowPower)
            {
                _cachedBattery = SampleBattery();
            }

            SystemPowerInfo systemPower = PowerCalculator.Calculate(
                cpuPower,
                cpuDramPower,
                gpuPower,
                chosenGpuIsDiscrete,
                _cachedBattery);

            return new HardwareSnapshot
            {
                CpuName = cpuName,
                CpuUsagePercent = cpuLoad,
                CpuTempC = cpuTemp,
                CpuPowerWatts = cpuPower,
                CpuDramPowerWatts = cpuDramPower,
                GpuName = gpuName,
                GpuUsagePercent = gpuLoad,
                GpuTempC = gpuTemp,
                GpuPowerWatts = gpuPower,
                GpuMemoryUsedMb = gpuMemUsed,
                GpuMemoryTotalMb = gpuMemTotal,
                SystemPower = systemPower,
                RamUsagePercent = ramPct,
                RamUsedGb = ramUsedGb,
                RamTotalGb = ramTotalGb,
                UploadBytesPerSec = network.UploadBytesPerSec,
                DownloadBytesPerSec = network.DownloadBytesPerSec,
                SessionUploadBytes = network.SessionUploadBytes,
                SessionDownloadBytes = network.SessionDownloadBytes,
                ActiveNetworkLabel = network.ActiveLabel,
                StorageDrives = _cachedDrives,
                LogicalVolumes = _cachedVolumes,
                Battery = _cachedBattery,
                Fans = _cachedFans,
                PawnIoInstalled = pawnIoInstalled,
                CpuTempFromWmiFallback = cpuTempFromWmi,
                TimestampUtc = DateTimeOffset.UtcNow
            };
        }
    }

    private void InitializeComputer()
    {
        _cpuHardware = null;
        _gpuHardwareList.Clear();
        _gpuEnforcedPowerLimits.Clear();
        _storageHardwareList.Clear();
        _batteryHardwareList.Clear();
        _fanContainerHardwareList.Clear();
        _gpuOptions = [];

        try
        {
            var computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsStorageEnabled = true,
                IsBatteryEnabled = true,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsMemoryEnabled = false,
                IsNetworkEnabled = false,
                IsPsuEnabled = false
            };

            computer.Open();
            _computer = computer;

            var gpuOpts = new List<DeviceOption>();
            int nvidiaOrdinal = 0;
            foreach (IHardware hw in computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu when _cpuHardware is null:
                        _cpuHardware = hw;
                        break;
                    case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                        _gpuHardwareList.Add(hw);
                        string gpuId = hw.Identifier.ToString();
                        bool discrete = SensorSelector.IsDiscreteGpu(hw.HardwareType.ToString(), hw.Name);
                        gpuOpts.Add(new DeviceOption(gpuId, hw.Name, discrete));
                        if (hw.HardwareType == HardwareType.GpuNvidia)
                        {
                            int nvidiaIndex = ParseTrailingIndexOrDefault(gpuId, nvidiaOrdinal);
                            nvidiaOrdinal++;
                            double? limitWatts = NvmlPowerLimitReader.TryGetPowerLimitWatts(nvidiaIndex, hw.Name);
                            if (limitWatts.HasValue)
                            {
                                _gpuEnforcedPowerLimits[gpuId] = limitWatts.Value;
                            }
                        }
                        break;
                    case HardwareType.Storage:
                        _storageHardwareList.Add(hw);
                        break;
                    case HardwareType.Battery:
                        _batteryHardwareList.Add(hw);
                        break;
                    case HardwareType.Motherboard or HardwareType.Cooler or HardwareType.EmbeddedController or HardwareType.SuperIO:
                        _fanContainerHardwareList.Add(hw);
                        break;
                }
            }

            _gpuOptions = gpuOpts;
        }
        catch
        {
            _computer = null;
        }
    }

    private IReadOnlyList<StorageDriveInfo> SampleStorageDrives()
    {
        if (_storageHardwareList.Count == 0)
        {
            return [];
        }

        var list = new List<StorageDriveInfo>(_storageHardwareList.Count);
        foreach (IHardware drive in _storageHardwareList)
        {
            try
            {
                UpdateHardwareTree(drive);
                List<SensorReading> readings = CollectSensors(drive);
                list.Add(SensorSelector.SelectStorageMetrics(drive.Name, readings));
            }
            catch
            {
                // Skip failing drive node without breaking snapshot.
            }
        }

        return list;
    }

    private static IReadOnlyList<LogicalVolumeInfo> SampleLogicalVolumes()
    {
        var list = new List<LogicalVolumeInfo>(4);
        try
        {
            const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                if (di.DriveType != DriveType.Fixed || !di.IsReady || di.TotalSize <= 0)
                {
                    continue;
                }

                string label = di.Name.TrimEnd('\\');
                double freeGb = di.AvailableFreeSpace / bytesPerGb;
                double totalGb = di.TotalSize / bytesPerGb;
                list.Add(new LogicalVolumeInfo(label, freeGb, totalGb));
            }
        }
        catch
        {
            // Ignore transient drive enumeration errors.
        }

        return list;
    }

    private BatteryInfo SampleBattery()
    {
        bool? acOnline = null;
        double? chargePctFallback = null;
        int? etaFallback = null;

        if (Win32Interop.GetSystemPowerStatus(out Win32Interop.SYSTEM_POWER_STATUS ps))
        {
            if ((ps.BatteryFlag & 128) != 0 && _batteryHardwareList.Count == 0)
            {
                return new BatteryInfo(BatteryChargeStatus.NoBattery, null, null, null, null, null);
            }

            if (ps.ACLineStatus == 1)
            {
                acOnline = true;
            }
            else if (ps.ACLineStatus == 0)
            {
                acOnline = false;
            }

            if (ps.BatteryLifePercent <= 100)
            {
                chargePctFallback = ps.BatteryLifePercent;
            }

            if (ps.BatteryLifeTime > 0)
            {
                etaFallback = ps.BatteryLifeTime;
            }
        }

        var combinedSensors = new List<SensorReading>(16);
        foreach (IHardware bat in _batteryHardwareList)
        {
            try
            {
                UpdateHardwareTree(bat);
                combinedSensors.AddRange(CollectSensors(bat));
            }
            catch
            {
                // Ignore individual battery node error.
            }
        }

        if (combinedSensors.Count == 0 && !acOnline.HasValue && !chargePctFallback.HasValue)
        {
            return new BatteryInfo(BatteryChargeStatus.NoBattery, null, null, null, null, null);
        }

        BatteryInfo info = SensorSelector.SelectBatteryMetrics(
            combinedSensors,
            acOnline,
            chargePctFallback,
            etaFallback);

        BatteryIoctlSnapshot? ioctl = BatteryIoctlReader.TryRead();
        if (ioctl is { } batIoctl)
        {
            BatteryChargeStatus status = info.Status;
            double? power = info.PowerWatts;

            if (batIoctl.Status != BatteryChargeStatus.Unknown &&
                (status == BatteryChargeStatus.Unknown || !power.HasValue || (batIoctl.PowerWatts is > 0.05 && power is <= 0.05)))
            {
                status = batIoctl.Status;
                power = batIoctl.PowerWatts ?? power;
            }

            info = info with
            {
                Status = status,
                PowerWatts = power ?? batIoctl.PowerWatts,
                VoltageVolts = info.VoltageVolts ?? batIoctl.VoltageVolts,
                HealthPercent = info.HealthPercent ?? batIoctl.HealthPercent,
                CycleCount = info.CycleCount ?? batIoctl.CycleCount
            };
        }

        if (!info.PowerWatts.HasValue || !info.HealthPercent.HasValue)
        {
            info = MergeBatteryWmiFallback(info, acOnline);
        }

        return info;
    }

    private BatteryInfo MergeBatteryWmiFallback(BatteryInfo current, bool? acOnline)
    {
        if (_wmiBatterySupported == false)
        {
            return current;
        }

        try
        {
            double? powerWatts = current.PowerWatts;
            BatteryChargeStatus status = current.Status;
            double? voltage = current.VoltageVolts;
            double? health = current.HealthPercent;

            using (var statusSearcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT Charging, Discharging, ChargeRate, DischargeRate, Voltage, PowerOnline FROM BatteryStatus"))
            {
                foreach (ManagementBaseObject obj in statusSearcher.Get())
                {
                    using (obj)
                    {
                        _wmiBatterySupported = true;
                        bool charging = obj["Charging"] is bool c && c;
                        bool discharging = obj["Discharging"] is bool d && d;
                        uint chargeMw = obj["ChargeRate"] is not null ? Convert.ToUInt32(obj["ChargeRate"]) : 0;
                        uint dischargeMw = obj["DischargeRate"] is not null ? Convert.ToUInt32(obj["DischargeRate"]) : 0;

                        if (!voltage.HasValue && obj["Voltage"] is not null)
                        {
                            double v = Convert.ToDouble(obj["Voltage"]) / 1000.0;
                            if (v is >= 1.0 and <= 30.0)
                            {
                                voltage = v;
                            }
                        }

                        if (!powerWatts.HasValue)
                        {
                            if (charging && chargeMw is > 0 and < 500_000)
                            {
                                status = BatteryChargeStatus.Charging;
                                powerWatts = chargeMw / 1000.0;
                            }
                            else if (discharging && dischargeMw is > 0 and < 500_000)
                            {
                                status = BatteryChargeStatus.Discharging;
                                powerWatts = dischargeMw / 1000.0;
                            }
                            else if (acOnline == true || (obj["PowerOnline"] is bool p && p))
                            {
                                status = BatteryChargeStatus.PluggedInIdle;
                                powerWatts = 0.0;
                            }
                        }

                        break;
                    }
                }
            }

            if (!health.HasValue)
            {
                double? fullCap = ReadSingleWmiDouble(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
                double? designedCap = ReadSingleWmiDouble(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
                if (fullCap is > 0 && designedCap is > 0)
                {
                    health = Math.Clamp((fullCap.Value / designedCap.Value) * 100.0, 0.0, 100.0);
                }
            }

            return current with
            {
                Status = status,
                PowerWatts = powerWatts,
                VoltageVolts = voltage,
                HealthPercent = health
            };
        }
        catch
        {
            _wmiBatterySupported ??= false;
            return current;
        }
    }

    private IReadOnlyList<FanInfo> SampleFans(IHardware? activeGpu)
    {
        var candidates = new List<(string Id, string Name, float? Rpm, float? ControlPct)>();

        foreach (IHardware container in _fanContainerHardwareList)
        {
            try
            {
                UpdateHardwareTree(container);
                AppendFanCandidatesRecursive(container, candidates);
            }
            catch
            {
                // Ignore individual controller/motherboard error.
            }
        }

        if (activeGpu is not null)
        {
            AppendFanCandidatesRecursive(activeGpu, candidates);
        }

        IReadOnlyList<FanInfo> filtered = SensorSelector.FilterDisplayFans(candidates, _seenActiveFanIds);
        if (filtered.Count > 0)
        {
            return filtered;
        }

        IReadOnlyList<FanInfo> lenovoFans = ReadLenovoWmiFansFallback();
        if (lenovoFans.Count > 0)
        {
            return lenovoFans;
        }

        return ReadCimFansFallback();
    }

    private static void AppendFanCandidatesRecursive(
        IHardware hardware,
        List<(string Id, string Name, float? Rpm, float? ControlPct)> candidates)
    {
        var controlSensors = hardware.Sensors
            .Where(s => s.SensorType == SensorType.Control)
            .ToList();

        foreach (ISensor sensor in hardware.Sensors)
        {
            if (sensor.SensorType != SensorType.Fan)
            {
                continue;
            }

            float? matchedControl = null;
            foreach (ISensor ctrl in controlSensors)
            {
                if (ctrl.Index == sensor.Index ||
                    string.Equals(ctrl.Name, sensor.Name, StringComparison.OrdinalIgnoreCase))
                {
                    matchedControl = ctrl.Value;
                    break;
                }
            }

            candidates.Add((
                sensor.Identifier.ToString(),
                sensor.Name,
                sensor.Value,
                matchedControl));
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            AppendFanCandidatesRecursive(sub, candidates);
        }
    }

    private IReadOnlyList<FanInfo> ReadLenovoWmiFansFallback()
    {
        if (_lenovoOtherMethodSupported != false)
        {
            try
            {
                var fans = new List<FanInfo>(2);
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_OTHER_METHOD");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using (obj)
                    {
                        _lenovoOtherMethodSupported = true;
                        TryInvokeLenovoOtherFeature(obj, 0x04030001u, "CPU Fan", fans);
                        TryInvokeLenovoOtherFeature(obj, 0x04030002u, "GPU Fan", fans);
                        break;
                    }
                }

                if (_lenovoOtherMethodSupported == true && fans.Count > 0)
                {
                    return fans;
                }

                _lenovoOtherMethodSupported ??= false;
            }
            catch
            {
                _lenovoOtherMethodSupported = false;
            }
        }

        if (_lenovoGameZoneSupported != false)
        {
            try
            {
                var fans = new List<FanInfo>(2);
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using (obj)
                    {
                        _lenovoGameZoneSupported = true;
                        TryInvokeScalarMethod(obj, "GetFan1Speed", "CPU Fan", fans);
                        TryInvokeScalarMethod(obj, "GetFan2Speed", "GPU Fan", fans);
                        if (fans.Count == 0)
                        {
                            TryInvokeScalarMethod(obj, "GetCPUFanSpeed", "CPU Fan", fans);
                            TryInvokeScalarMethod(obj, "GetGPUFanSpeed", "GPU Fan", fans);
                        }

                        break;
                    }
                }

                if (fans.Count > 0)
                {
                    return fans;
                }

                _lenovoGameZoneSupported ??= false;
            }
            catch
            {
                _lenovoGameZoneSupported = false;
            }
        }

        if (_lenovoFanMethodSupported != false)
        {
            try
            {
                var fans = new List<FanInfo>(2);
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_FAN_METHOD");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using (obj)
                    {
                        _lenovoFanMethodSupported = true;
                        TryInvokeLenovoFanSpeed(obj, 0, "CPU Fan", fans);
                        TryInvokeLenovoFanSpeed(obj, 1, "GPU Fan", fans);
                        break;
                    }
                }

                if (_lenovoFanMethodSupported == true && fans.Count > 0)
                {
                    return fans;
                }

                _lenovoFanMethodSupported ??= false;
            }
            catch
            {
                _lenovoFanMethodSupported = false;
            }
        }

        return [];
    }

    private static void TryInvokeLenovoOtherFeature(
        ManagementObject wmiObj,
        uint capabilityId,
        string label,
        List<FanInfo> destination)
    {
        try
        {
            using ManagementBaseObject inParams = wmiObj.GetMethodParameters("GetFeatureValue");
            inParams["IDs"] = capabilityId;
            using ManagementBaseObject? outParams = wmiObj.InvokeMethod("GetFeatureValue", inParams, null);
            int? rpm = ExtractIntReturnValue(outParams);
            if (rpm is >= 0 and <= 15_000)
            {
                destination.Add(new FanInfo(label, rpm.Value));
            }
        }
        catch
        {
            // Ignore unsupported capability ID.
        }
    }

    private static void TryInvokeLenovoFanSpeed(
        ManagementObject wmiObj,
        int fanId,
        string label,
        List<FanInfo> destination)
    {
        try
        {
            using ManagementBaseObject inParams = wmiObj.GetMethodParameters("Fan_GetCurrentFanSpeed");
            foreach (PropertyData prop in inParams.Properties)
            {
                prop.Value = fanId;
                break;
            }

            using ManagementBaseObject? outParams = wmiObj.InvokeMethod("Fan_GetCurrentFanSpeed", inParams, null);
            int? rpm = ExtractIntReturnValue(outParams);
            if (rpm is >= 0 and <= 15_000)
            {
                destination.Add(new FanInfo(label, rpm.Value));
            }
        }
        catch
        {
            // Ignore unsupported fan channel.
        }
    }

    private static void TryInvokeScalarMethod(
        ManagementObject wmiObj,
        string methodName,
        string label,
        List<FanInfo> destination)
    {
        try
        {
            using ManagementBaseObject? outParams = wmiObj.InvokeMethod(methodName, null, null);
            int? rpm = ExtractIntReturnValue(outParams);
            if (rpm is >= 0 and <= 15_000)
            {
                destination.Add(new FanInfo(label, rpm.Value));
            }
        }
        catch
        {
            // Ignore missing method.
        }
    }

    private static int? ExtractIntReturnValue(ManagementBaseObject? outParams)
    {
        if (outParams is null)
        {
            return null;
        }

        foreach (string key in new[] { "value", "Data", "return" })
        {
            try
            {
                object? val = outParams[key];
                if (val is not null)
                {
                    return Convert.ToInt32(val);
                }
            }
            catch
            {
                // Property may not exist on this WMI method.
            }
        }

        foreach (PropertyData prop in outParams.Properties)
        {
            if (prop.Value is null)
            {
                continue;
            }

            try
            {
                return Convert.ToInt32(prop.Value);
            }
            catch
            {
                // Try next property.
            }
        }

        return null;
    }

    private IReadOnlyList<FanInfo> ReadCimFansFallback()
    {
        if (_cimFanSupported == false)
        {
            return [];
        }

        try
        {
            var fans = new List<FanInfo>();
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, DesiredSpeed FROM Win32_Fan");

            int idx = 1;
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    _cimFanSupported = true;
                    if (obj["DesiredSpeed"] is null)
                    {
                        continue;
                    }

                    int rpm = Convert.ToInt32(obj["DesiredSpeed"]);
                    if (rpm is >= 0 and <= 15_000)
                    {
                        string name = obj["Name"]?.ToString() ?? $"Fan {idx}";
                        fans.Add(new FanInfo(name, rpm));
                        idx++;
                    }
                }
            }

            if (fans.Count == 0)
            {
                _cimFanSupported ??= false;
            }

            return fans;
        }
        catch
        {
            _cimFanSupported = false;
            return [];
        }
    }

    private static double? ReadSingleWmiDouble(string scope, string query, string propertyName)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, query);
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj[propertyName] is not null)
                    {
                        return Convert.ToDouble(obj[propertyName]);
                    }
                }
            }
        }
        catch
        {
            // Ignore unsupported WMI class.
        }

        return null;
    }

    private void CloseComputer()
    {
        if (_computer is not null)
        {
            try
            {
                _computer.Close();
            }
            catch
            {
                // Ignore cleanup errors on hardware handle close.
            }

            _computer = null;
        }
    }

    private static void UpdateHardwareTree(IHardware hardware)
    {
        hardware.Update();
        foreach (IHardware sub in hardware.SubHardware)
        {
            UpdateHardwareTree(sub);
        }
    }

    private static List<SensorReading> CollectSensors(IHardware hardware)
    {
        var list = new List<SensorReading>(32);
        AppendSensorsRecursive(hardware, list);
        return list;
    }

    private static void AppendSensorsRecursive(IHardware hardware, List<SensorReading> destination)
    {
        foreach (ISensor sensor in hardware.Sensors)
        {
            destination.Add(new SensorReading(
                sensor.Name,
                sensor.SensorType.ToString(),
                sensor.Value));
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            AppendSensorsRecursive(sub, destination);
        }
    }

    private void PrimeCpuSystemTimes()
    {
        if (Win32Interop.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _prevIdleTime = idle.ToUInt64();
            _prevKernelTime = kernel.ToUInt64();
            _prevUserTime = user.ToUInt64();
            _hasPrevSystemTimes = true;
        }
    }

    private double? ReadCpuUsageFallback()
    {
        if (!Win32Interop.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return null;
        }

        ulong idleNow = idle.ToUInt64();
        ulong kernelNow = kernel.ToUInt64();
        ulong userNow = user.ToUInt64();

        if (!_hasPrevSystemTimes)
        {
            _prevIdleTime = idleNow;
            _prevKernelTime = kernelNow;
            _prevUserTime = userNow;
            _hasPrevSystemTimes = true;
            return null;
        }

        ulong idleDelta = idleNow >= _prevIdleTime ? idleNow - _prevIdleTime : 0;
        ulong kernelDelta = kernelNow >= _prevKernelTime ? kernelNow - _prevKernelTime : 0;
        ulong userDelta = userNow >= _prevUserTime ? userNow - _prevUserTime : 0;

        _prevIdleTime = idleNow;
        _prevKernelTime = kernelNow;
        _prevUserTime = userNow;

        ulong total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        double busy = total > idleDelta ? total - idleDelta : 0;
        return Math.Clamp((busy / total) * 100.0, 0.0, 100.0);
    }

    private static double? ReadCpuTempWmiFallback()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");

            double? maxCelsius = null;
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj["CurrentTemperature"] is null)
                    {
                        continue;
                    }

                    double rawTenthsKelvin = Convert.ToDouble(obj["CurrentTemperature"]);
                    double celsius = (rawTenthsKelvin / 10.0) - 273.15;
                    if (celsius is >= 10.0 and <= 120.0)
                    {
                        if (!maxCelsius.HasValue || celsius > maxCelsius.Value)
                        {
                            maxCelsius = celsius;
                        }
                    }
                }
            }

            return maxCelsius;
        }
        catch
        {
            return null;
        }
    }

    private static (double? UsagePercent, double UsedGb, double TotalGb) ReadMemoryStatus()
    {
        var mem = new Win32Interop.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>()
        };

        if (!Win32Interop.GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return (null, 0, 0);
        }

        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
        double totalGb = mem.ullTotalPhys / bytesPerGb;
        double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / bytesPerGb;
        double pct = mem.dwMemoryLoad;
        return (pct, usedGb, totalGb);
    }

    private NetworkMeasurement SampleNetwork(string? selectedAdapterId)
    {
        double elapsedSeconds = _networkWatch.Elapsed.TotalSeconds;
        _networkWatch.Restart();

        var samples = new List<NetworkAdapterSample>();
        var adapterMenuOptions = new List<DeviceOption>();

        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (NetworkInterface ni in interfaces)
            {
                bool isLoopback = ni.NetworkInterfaceType == NetworkInterfaceType.Loopback;
                bool isTunnel = ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel;
                bool isUp = ni.OperationalStatus == OperationalStatus.Up;

                long sent = 0;
                long received = 0;
                if (isUp && !isLoopback)
                {
                    try
                    {
                        IPInterfaceStatistics stats = ni.GetIPStatistics();
                        sent = stats.BytesSent;
                        received = stats.BytesReceived;
                    }
                    catch
                    {
                        continue;
                    }
                }

                var sample = new NetworkAdapterSample(
                    ni.Id,
                    ni.Name,
                    ni.Description,
                    ni.NetworkInterfaceType.ToString(),
                    isUp,
                    isLoopback,
                    isTunnel,
                    sent,
                    received);

                samples.Add(sample);

                if (isUp && !isLoopback)
                {
                    bool isPhysical = NetworkFilter.IsPhysicalAdapter(sample);
                    adapterMenuOptions.Add(new DeviceOption(
                        ni.Id,
                        $"{ni.Name} — {ni.Description}",
                        isPhysical));
                }
            }
        }
        catch
        {
            // Keep previously discovered options if enumeration transiently fails.
        }

        if (adapterMenuOptions.Count > 0)
        {
            _networkOptions = adapterMenuOptions
                .OrderByDescending(o => o.IsPreferred)
                .ThenBy(o => o.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return _networkTracker.Update(samples, selectedAdapterId, elapsedSeconds);
    }

    public static bool CheckPawnIoInstalled()
    {
        try
        {
            using RegistryKey? serviceKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (serviceKey is not null)
            {
                return true;
            }
        }
        catch
        {
            // Ignore registry permission errors and check driver file.
        }

        string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string driverPath = Path.Combine(sysDir, "drivers", "PawnIO.sys");
        if (File.Exists(driverPath))
        {
            return true;
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Directory.Exists(Path.Combine(programFiles, "PawnIO"));
    }

    private bool DetectHasBattery()
    {
        if (_batteryHardwareList.Count > 0)
        {
            return true;
        }

        return Win32Interop.GetSystemPowerStatus(out Win32Interop.SYSTEM_POWER_STATUS ps) &&
               (ps.BatteryFlag & 128) == 0;
    }

    private static int ParseTrailingIndexOrDefault(string hardwareId, int fallbackIndex)
    {
        int slashIdx = hardwareId.LastIndexOf('/');
        if (slashIdx >= 0 &&
            slashIdx + 1 < hardwareId.Length &&
            int.TryParse(hardwareId.AsSpan(slashIdx + 1), out int parsed) &&
            parsed >= 0)
        {
            return parsed;
        }

        return fallbackIndex;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CloseComputer();
        }
    }
}

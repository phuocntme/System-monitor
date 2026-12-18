using TaskbarMonitor.Core.Logic;
using TaskbarMonitor.Core.Models;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class SensorSelectorTests
{
    [Fact]
    public void SelectGpu_PrefersDiscreteOverIntegratedUnlessManuallySelected()
    {
        var igpu = new GpuCandidate("/gpu-intel/0", "Intel(R) UHD Graphics 770", "GpuIntel", []);
        var dgpu = new GpuCandidate("/gpu-nvidia/0", "NVIDIA GeForce RTX 4070", "GpuNvidia", []);
        var amdApu = new GpuCandidate("/gpu-amd/0", "AMD Radeon(TM) Graphics", "GpuAmd", []);
        var amdDiscrete = new GpuCandidate("/gpu-amd/1", "AMD Radeon RX 7800 XT", "GpuAmd", []);

        Assert.Equal(dgpu.Id, SensorSelector.SelectGpu([igpu, dgpu], null)?.Id);
        Assert.Equal(amdDiscrete.Id, SensorSelector.SelectGpu([amdApu, amdDiscrete], null)?.Id);
        Assert.Equal(igpu.Id, SensorSelector.SelectGpu([igpu, dgpu], igpu.Id)?.Id);
    }

    [Fact]
    public void IsDiscreteGpu_DistinguishesIntelArcDiscreteVsIntegrated()
    {
        Assert.True(SensorSelector.IsDiscreteGpu("GpuIntel", "Intel(R) Arc(TM) A770 Graphics"));
        Assert.True(SensorSelector.IsDiscreteGpu("GpuIntel", "Intel(R) Arc(TM) B580 Graphics"));
        Assert.False(SensorSelector.IsDiscreteGpu("GpuIntel", "Intel(R) Arc(TM) Graphics"));
        Assert.False(SensorSelector.IsDiscreteGpu("GpuIntel", "Intel(R) Iris(R) Xe Graphics"));
    }

    [Fact]
    public void SelectCpuTemperature_RespectsPriorityAndIgnoresDistanceToTjMax()
    {
        var sensors = new[]
        {
            new SensorReading("Core #0 Distance to TjMax", "Temperature", 45f),
            new SensorReading("Core #0", "Temperature", 61f),
            new SensorReading("Core (Tctl/Tdie)", "Temperature", 64f),
            new SensorReading("CPU Package", "Temperature", 66f)
        };

        Assert.Equal(66.0, SensorSelector.SelectCpuTemperature(sensors));

        var fallbackOnlyCore = new[]
        {
            new SensorReading("Core #0 Distance to TjMax", "Temperature", 42f),
            new SensorReading("Core #0", "Temperature", 57f),
            new SensorReading("Core #1", "Temperature", 63f),
            new SensorReading("Invalid", "Temperature", 250f)
        };

        Assert.Equal(63.0, SensorSelector.SelectCpuTemperature(fallbackOnlyCore));
    }

    [Fact]
    public void SelectGpuMetrics_ExtractsLoadTempAndVram()
    {
        var sensors = new[]
        {
            new SensorReading("GPU Core", "Load", 38.5f),
            new SensorReading("GPU Core", "Temperature", 59.0f),
            new SensorReading("GPU Memory Used", "SmallData", 3072f),
            new SensorReading("GPU Memory Total", "SmallData", 8192f)
        };

        Assert.Equal(38.5, SensorSelector.SelectGpuLoad(sensors));
        Assert.Equal(59.0, SensorSelector.SelectGpuTemperature(sensors));
        Assert.Equal((3072.0, 8192.0), SensorSelector.SelectGpuMemory(sensors));
    }

    [Fact]
    public void SelectCpuAndGpuPowerWatts_ExtractsPackagePower()
    {
        var cpuSensors = new[]
        {
            new SensorReading("CPU Cores", "Power", 18.2f),
            new SensorReading("CPU Package", "Power", 24.5f)
        };
        var gpuSensors = new[]
        {
            new SensorReading("GPU Package", "Power", 52.8f)
        };

        Assert.Equal(24.5, SensorSelector.SelectCpuPowerWatts(cpuSensors)!.Value, 3);
        Assert.Equal(52.8, SensorSelector.SelectGpuPowerWatts(gpuSensors)!.Value, 3);
    }

    [Fact]
    public void SelectGpuPowerWatts_RejectsBogusNvmlSpikeAgainstEnforcedAndLaptopCeilings()
    {
        var nvmlSpike = new[]
        {
            new SensorReading("GPU Package", "Power", 590.006f)
        };

        // Enforced limit ~95.976 W * 1.35 = ~129.57 W
        Assert.Null(SensorSelector.SelectGpuPowerWatts(nvmlSpike, 95.976 * 1.35));

        // Laptop fallback ceiling = 220 W
        Assert.Null(SensorSelector.SelectGpuPowerWatts(nvmlSpike, 220.0));

        // Desktop spike above 600 W ceiling
        var desktopSpike = new[]
        {
            new SensorReading("GPU Package", "Power", 655.35f)
        };
        Assert.Null(SensorSelector.SelectGpuPowerWatts(desktopSpike));

        // Invalid readings and invalid ceiling
        var invalidReadings = new[]
        {
            new SensorReading("GPU Package", "Power", -5f),
            new SensorReading("GPU Core", "Power", float.NaN),
            new SensorReading("GPU Total", "Power", float.PositiveInfinity)
        };
        Assert.Null(SensorSelector.SelectGpuPowerWatts(invalidReadings));
        Assert.Null(SensorSelector.SelectGpuPowerWatts([new SensorReading("GPU Package", "Power", 50f)], 0));

        // Valid reading within enforced ceiling
        var validSensors = new[]
        {
            new SensorReading("GPU Package", "Power", 95.5f)
        };
        Assert.Equal(95.5, SensorSelector.SelectGpuPowerWatts(validSensors, 95.976 * 1.35)!.Value, 3);
    }

    [Fact]
    public void IsLaptopGpuOrSystem_DetectsBatteryAndMobileGpuNames()
    {
        Assert.True(SensorSelector.IsLaptopGpuOrSystem("NVIDIA GeForce RTX 4090", hasBattery: true));
        Assert.True(SensorSelector.IsLaptopGpuOrSystem("NVIDIA GeForce RTX 4050 Laptop GPU", hasBattery: false));
        Assert.True(SensorSelector.IsLaptopGpuOrSystem("NVIDIA GeForce RTX 3080 Max-Q", hasBattery: false));
        Assert.True(SensorSelector.IsLaptopGpuOrSystem("Intel Arc A770M Mobile", hasBattery: false));
        Assert.False(SensorSelector.IsLaptopGpuOrSystem("NVIDIA GeForce RTX 4090", hasBattery: false));
    }

    [Fact]
    public void SelectBatteryMetrics_RejectsOutOfRangeRateSentinels()
    {
        var bogusDischarging = new[]
        {
            new SensorReading("Charge Level", "Level", 78f),
            new SensorReading("Discharge Rate", "Power", 655.35f),
            new SensorReading("Charge/Discharge Rate", "Power", -550.0f)
        };

        BatteryInfo info = SensorSelector.SelectBatteryMetrics(bogusDischarging, acOnlineFallback: false, 78, null);
        Assert.Equal(BatteryChargeStatus.Discharging, info.Status);
        Assert.Null(info.PowerWatts);

        var bogusCharging = new[]
        {
            new SensorReading("Charge Level", "Level", 78f),
            new SensorReading("Charge Rate", "Power", 500.5f)
        };

        BatteryInfo chargingInfo = SensorSelector.SelectBatteryMetrics(bogusCharging, acOnlineFallback: true, 78, null);
        Assert.Equal(BatteryChargeStatus.PluggedInIdle, chargingInfo.Status);
        Assert.Equal(0.0, chargingInfo.PowerWatts);
    }

    [Fact]
    public void SelectStorageMetrics_ExtractsThroughputTempAndRemainingLifeWithoutUsedSpace()
    {
        var sensors = new[]
        {
            new SensorReading("Composite Temperature", "Temperature", 43f),
            new SensorReading("Read Rate", "Throughput", 125_829_120f),
            new SensorReading("Write Rate", "Throughput", 52_428_800f),
            new SensorReading("Total Activity", "Load", 14.5f),
            new SensorReading("Used Space", "Level", 48f),
            new SensorReading("Remaining Life", "Level", 96f)
        };

        StorageDriveInfo drive = SensorSelector.SelectStorageMetrics("Samsung SSD 990 PRO 1TB", sensors);

        Assert.Equal("Samsung SSD 990 PRO 1TB", drive.Name);
        Assert.Equal(43.0, drive.TemperatureC);
        Assert.Equal(125_829_120.0, drive.ReadBytesPerSec);
        Assert.Equal(52_428_800.0, drive.WriteBytesPerSec);
        Assert.Equal(14.5, drive.ActivityPercent);
        Assert.Equal(96.0, drive.RemainingLifePercent);
    }

    [Fact]
    public void SelectBatteryMetrics_HandlesChargingDischargingIdleAndHealth()
    {
        var chargingSensors = new[]
        {
            new SensorReading("Charge Level", "Level", 64f),
            new SensorReading("Degradation Level", "Level", 8f),
            new SensorReading("Charge Rate", "Power", 42.5f),
            new SensorReading("Voltage", "Voltage", 15.8f)
        };

        BatteryInfo charging = SensorSelector.SelectBatteryMetrics(chargingSensors, true, 64, null);
        Assert.Equal(BatteryChargeStatus.Charging, charging.Status);
        Assert.Equal(42.5, charging.PowerWatts);
        Assert.Equal(92.0, charging.HealthPercent);
        Assert.Equal(15.8, charging.VoltageVolts!.Value, 3);

        var dischargingSensors = new[]
        {
            new SensorReading("Charge Level", "Level", 50f),
            new SensorReading("Designed Capacity", "Energy", 80_000f),
            new SensorReading("Fully-Charged Capacity", "Energy", 72_000f),
            new SensorReading("Charge/Discharge Rate", "Power", -18.4f),
            new SensorReading("Remaining Time (Estimated)", "TimeSpan", 7500f)
        };

        BatteryInfo discharging = SensorSelector.SelectBatteryMetrics(dischargingSensors, false, 50, null);
        Assert.Equal(BatteryChargeStatus.Discharging, discharging.Status);
        Assert.Equal(18.4, discharging.PowerWatts!.Value, 3);
        Assert.Equal(90.0, discharging.HealthPercent);
        Assert.Equal(7500, discharging.EstimatedRemainingSeconds);

        var idleSensors = new[]
        {
            new SensorReading("Charge Level", "Level", 80f),
            new SensorReading("Charge Rate", "Power", 0f),
            new SensorReading("Discharge Rate", "Power", 0f)
        };

        BatteryInfo idle = SensorSelector.SelectBatteryMetrics(idleSensors, true, 80, null);
        Assert.Equal(BatteryChargeStatus.PluggedInIdle, idle.Status);
        Assert.Equal(0.0, idle.PowerWatts);
    }

    [Fact]
    public void FilterDisplayFans_KeepsActiveFansRemembersSpunDownAndCapsIdleDesktopHeaders()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // 6 unplugged desktop headers at 0 RPM -> cap to 2 primary-named headers
        var allZero = new (string Id, string Name, float? Rpm, float? ControlPct)[]
        {
            ("/mb/fan/0", "CPU Fan", 0f, null),
            ("/mb/fan/1", "System Fan #1", 0f, null),
            ("/mb/fan/2", "Chassis Fan #2", 0f, null),
            ("/mb/fan/3", "Chassis Fan #3", 0f, null),
            ("/mb/fan/4", "Chassis Fan #4", 0f, null),
            ("/mb/fan/5", "Pump Fan", 0f, null)
        };

        IReadOnlyList<FanInfo> idleOnly = SensorSelector.FilterDisplayFans(allZero, seen);
        Assert.Equal(2, idleOnly.Count);
        Assert.Equal("CPU Fan", idleOnly[0].Name);

        // Now Fan #0 and GPU Fan spin up; Fan #2 stays 0 (never seen) and is excluded
        var active = new (string Id, string Name, float? Rpm, float? ControlPct)[]
        {
            ("/mb/fan/0", "CPU Fan", 2150f, 45f),
            ("/gpu/fan/0", "GPU Fan", 1800f, 40f),
            ("/mb/fan/2", "Chassis Fan #2", 0f, null)
        };

        IReadOnlyList<FanInfo> running = SensorSelector.FilterDisplayFans(active, seen);
        Assert.Equal(2, running.Count);
        Assert.Equal(2150, running[0].Rpm);
        Assert.Equal(45.0, running[0].ControlPercent);

        // Later CPU Fan stops (0 RPM idle) -> still shown because it was seen active!
        var spunDown = new (string Id, string Name, float? Rpm, float? ControlPct)[]
        {
            ("/mb/fan/0", "CPU Fan", 0f, null),
            ("/gpu/fan/0", "GPU Fan", 1400f, 30f),
            ("/mb/fan/2", "Chassis Fan #2", 0f, null)
        };

        IReadOnlyList<FanInfo> remembered = SensorSelector.FilterDisplayFans(spunDown, seen);
        Assert.Equal(2, remembered.Count);
        Assert.Equal("CPU Fan", remembered[0].Name);
        Assert.Equal(0, remembered[0].Rpm);
    }
}

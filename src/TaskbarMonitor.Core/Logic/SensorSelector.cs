using System.Text.RegularExpressions;
using TaskbarMonitor.Core.Models;

namespace TaskbarMonitor.Core.Logic;

public sealed record SensorReading(string Name, string SensorKind, float? Value);

public sealed record GpuCandidate(
    string Id,
    string Name,
    string Vendor,
    IReadOnlyList<SensorReading> Sensors);

public static partial class SensorSelector
{
    private static readonly string[] CpuTempPriority =
    [
        "CPU Package",
        "Core (Tctl/Tdie)",
        "Tctl/Tdie",
        "Package",
        "Core Average",
        "CPU Die (average)",
        "Core Max"
    ];

    private static readonly string[] GpuTempPriority =
    [
        "GPU Core",
        "GPU Package",
        "GPU VR SoC",
        "GPU Hot Spot"
    ];

    private static readonly string[] GpuLoadPriority =
    [
        "GPU Core",
        "D3D 3D"
    ];

    private static readonly string[] StorageTempPriority =
    [
        "Temperature",
        "Composite Temperature",
        "Temperature 1",
        "Drive Temperature"
    ];

    [GeneratedRegex(@"\b(A|B)[3579]\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntelDiscreteArcRegex();

    [GeneratedRegex(@"\b(RX|R9|R7|R5|PRO\s+W|PRO\s+V|HD\s+\d{4}|VEGA\s+(56|64|FE))\b", RegexOptions.IgnoreCase)]
    private static partial Regex AmdDiscreteRegex();

    public static bool IsDiscreteGpu(string vendor, string name)
    {
        if (string.Equals(vendor, "GpuNvidia", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Quadro", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("RTX", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(vendor, "GpuAmd", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
        {
            if (AmdDiscreteRegex().IsMatch(name))
            {
                return true;
            }

            if (name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("610M", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("680M", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("760M", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("780M", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("880M", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("890M", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return !name.Contains("Vega", StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(vendor, "GpuIntel", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return IntelDiscreteArcRegex().IsMatch(name);
        }

        return false;
    }

    public static bool IsLaptopGpuOrSystem(string? gpuName, bool hasBattery)
    {
        if (hasBattery)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(gpuName))
        {
            return false;
        }

        return gpuName.Contains("Laptop GPU", StringComparison.OrdinalIgnoreCase) ||
               gpuName.Contains("Max-Q", StringComparison.OrdinalIgnoreCase) ||
               gpuName.Contains("Mobile", StringComparison.OrdinalIgnoreCase);
    }

    public static GpuCandidate? SelectGpu(IReadOnlyList<GpuCandidate> gpus, string? selectedGpuId)
    {
        if (gpus.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(selectedGpuId))
        {
            foreach (GpuCandidate gpu in gpus)
            {
                if (string.Equals(gpu.Id, selectedGpuId, StringComparison.Ordinal))
                {
                    return gpu;
                }
            }
        }

        foreach (GpuCandidate gpu in gpus)
        {
            if (IsDiscreteGpu(gpu.Vendor, gpu.Name))
            {
                return gpu;
            }
        }

        return gpus[0];
    }

    public static double? SelectCpuLoad(IReadOnlyList<SensorReading> sensors)
    {
        double? exact = FindValidSensor(sensors, "Load", ["CPU Total", "Total"], 0, 100);
        if (exact.HasValue)
        {
            return exact;
        }

        foreach (SensorReading sensor in sensors)
        {
            if (IsValidSensor(sensor, "Load", 0, 100) &&
                sensor.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
            {
                return sensor.Value!.Value;
            }
        }

        return null;
    }

    public static double? SelectCpuTemperature(IReadOnlyList<SensorReading> sensors)
    {
        double? prioritized = FindValidSensor(sensors, "Temperature", CpuTempPriority, 1, 130);
        if (prioritized.HasValue)
        {
            return prioritized;
        }

        double? maxCoreTemp = null;
        foreach (SensorReading sensor in sensors)
        {
            if (!IsValidSensor(sensor, "Temperature", 1, 130))
            {
                continue;
            }

            if (sensor.Name.Contains("Distance to TjMax", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (sensor.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.StartsWith("CPU Core", StringComparison.OrdinalIgnoreCase))
            {
                double val = sensor.Value!.Value;
                if (!maxCoreTemp.HasValue || val > maxCoreTemp.Value)
                {
                    maxCoreTemp = val;
                }
            }
        }

        return maxCoreTemp;
    }

    public static double? SelectGpuLoad(IReadOnlyList<SensorReading> sensors)
    {
        double? prioritized = FindValidSensor(sensors, "Load", GpuLoadPriority, 0, 100);
        if (prioritized.HasValue)
        {
            return prioritized;
        }

        foreach (SensorReading sensor in sensors)
        {
            if (IsValidSensor(sensor, "Load", 0, 100) &&
                sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            {
                return sensor.Value!.Value;
            }
        }

        foreach (SensorReading sensor in sensors)
        {
            if (IsValidSensor(sensor, "Load", 0, 100))
            {
                return sensor.Value!.Value;
            }
        }

        return null;
    }

    public static double? SelectGpuTemperature(IReadOnlyList<SensorReading> sensors)
    {
        double? prioritized = FindValidSensor(sensors, "Temperature", GpuTempPriority, 1, 130);
        if (prioritized.HasValue)
        {
            return prioritized;
        }

        foreach (SensorReading sensor in sensors)
        {
            if (IsValidSensor(sensor, "Temperature", 1, 130))
            {
                return sensor.Value!.Value;
            }
        }

        return null;
    }

    public static (double? UsedMb, double? TotalMb) SelectGpuMemory(IReadOnlyList<SensorReading> sensors)
    {
        double? used = FindValidSensor(sensors, "SmallData", ["GPU Memory Used", "D3D Dedicated Memory Used"], 0, 1_048_576);
        double? total = FindValidSensor(sensors, "SmallData", ["GPU Memory Total", "D3D Dedicated Memory Total"], 1, 1_048_576);
        return (used, total);
    }

    public static double? SelectCpuPowerWatts(IReadOnlyList<SensorReading> sensors)
    {
        return FindValidSensor(sensors, "Power", ["CPU Package", "Package", "CPU Cores", "CPU PPT"], 0, 500);
    }

    public static double? SelectGpuPowerWatts(IReadOnlyList<SensorReading> sensors, double maxValidWatts = 600.0)
    {
        if (double.IsNaN(maxValidWatts) || double.IsInfinity(maxValidWatts) || maxValidWatts <= 0.0)
        {
            return null;
        }

        double? prioritized = FindValidSensor(sensors, "Power", ["GPU Package", "GPU Board Power", "GPU Power", "Total Power", "GPU Core", "GPU Total"], 0, maxValidWatts);
        if (prioritized.HasValue)
        {
            return prioritized;
        }

        foreach (SensorReading sensor in sensors)
        {
            if (IsValidSensor(sensor, "Power", 0, maxValidWatts))
            {
                return sensor.Value!.Value;
            }
        }

        return null;
    }

    public static double? SelectCpuDramPowerWatts(IReadOnlyList<SensorReading> sensors)
    {
        return FindValidSensor(sensors, "Power", ["CPU Memory", "DRAM", "Memory"], 0, 100);
    }

    public static StorageDriveInfo SelectStorageMetrics(string name, IReadOnlyList<SensorReading> sensors)
    {
        double? temp = FindValidSensor(sensors, "Temperature", StorageTempPriority, 1, 115);
        if (!temp.HasValue)
        {
            foreach (SensorReading sensor in sensors)
            {
                if (IsValidSensor(sensor, "Temperature", 1, 115))
                {
                    temp = sensor.Value!.Value;
                    break;
                }
            }
        }

        double? readBps = FindValidSensor(sensors, "Throughput", ["Read Rate"], 0, 20_000_000_000);
        double? writeBps = FindValidSensor(sensors, "Throughput", ["Write Rate"], 0, 20_000_000_000);
        double? activityPct = FindValidSensor(sensors, "Load", ["Total Activity"], 0, 100);
        double? remainingLifePct = FindValidSensor(sensors, "Level", ["Remaining Life"], 0, 100);

        return new StorageDriveInfo(
            string.IsNullOrWhiteSpace(name) ? "Storage Drive" : name,
            temp,
            readBps,
            writeBps,
            activityPct,
            remainingLifePct);
    }

    public static BatteryInfo SelectBatteryMetrics(
        IReadOnlyList<SensorReading> sensors,
        bool? acOnlineFallback,
        double? chargePctFallback,
        int? remainingSecFallback)
    {
        double? chargePct = FindValidSensor(sensors, "Level", ["Charge Level"], 0, 100) ?? chargePctFallback;

        double? healthPct = null;
        double? degradation = FindValidSensor(sensors, "Level", ["Degradation Level"], 0, 100);
        if (degradation.HasValue)
        {
            healthPct = Math.Clamp(100.0 - degradation.Value, 0.0, 100.0);
        }
        else
        {
            double? fullCap = FindValidSensor(sensors, "Energy", ["Fully-Charged Capacity"], 1, 10_000_000);
            double? designedCap = FindValidSensor(sensors, "Energy", ["Designed Capacity"], 1, 10_000_000);
            if (fullCap.HasValue && designedCap.HasValue && designedCap.Value > 0)
            {
                healthPct = Math.Clamp((fullCap.Value / designedCap.Value) * 100.0, 0.0, 100.0);
            }
        }

        double? chargeRate = FindValidSensor(sensors, "Power", ["Charge Rate"], 0, 500);
        double? dischargeRate = FindValidSensor(sensors, "Power", ["Discharge Rate"], 0, 500);
        double? netRate = FindValidSensor(sensors, "Power", ["Charge/Discharge Rate"], -500, 500);
        bool hasPowerSensor = chargeRate.HasValue || dischargeRate.HasValue || netRate.HasValue;

        BatteryChargeStatus status;
        double? powerWatts;

        if (chargeRate is > 0.05)
        {
            status = BatteryChargeStatus.Charging;
            powerWatts = chargeRate.Value;
        }
        else if (netRate is > 0.05)
        {
            status = BatteryChargeStatus.Charging;
            powerWatts = netRate.Value;
        }
        else if (dischargeRate is > 0.05)
        {
            status = BatteryChargeStatus.Discharging;
            powerWatts = dischargeRate.Value;
        }
        else if (netRate is < -0.05)
        {
            status = BatteryChargeStatus.Discharging;
            powerWatts = Math.Abs(netRate.Value);
        }
        else if (acOnlineFallback == false && (hasPowerSensor || chargePct.HasValue))
        {
            status = BatteryChargeStatus.Discharging;
            powerWatts = hasPowerSensor ? 0.0 : null;
        }
        else if (acOnlineFallback == true)
        {
            status = BatteryChargeStatus.PluggedInIdle;
            powerWatts = 0.0;
        }
        else
        {
            status = BatteryChargeStatus.Unknown;
            powerWatts = null;
        }

        double? voltage = FindValidSensor(sensors, "Voltage", ["Voltage"], 1, 30);

        int? etaSec = null;
        double? lhmEta = FindValidSensor(sensors, "TimeSpan", ["Remaining Time (Estimated)"], 1, 864_000);
        if (lhmEta.HasValue)
        {
            etaSec = (int)Math.Round(lhmEta.Value);
        }
        else if (remainingSecFallback is > 0 and < 864_000)
        {
            etaSec = remainingSecFallback.Value;
        }

        return new BatteryInfo(status, chargePct, powerWatts, healthPct, voltage, etaSec);
    }

    public static IReadOnlyList<FanInfo> FilterDisplayFans(
        IReadOnlyList<(string Id, string Name, float? Rpm, float? ControlPct)> candidates,
        ISet<string> seenActiveIds)
    {
        var valid = new List<(string Id, string Name, int Rpm, double? ControlPct)>();
        foreach (var candidate in candidates)
        {
            if (!candidate.Rpm.HasValue || float.IsNaN(candidate.Rpm.Value) || float.IsInfinity(candidate.Rpm.Value))
            {
                continue;
            }

            if (candidate.Rpm.Value is < 0 or > 15_000)
            {
                continue;
            }

            int rpm = (int)Math.Round(candidate.Rpm.Value);
            double? controlPct = candidate.ControlPct.HasValue &&
                                 !float.IsNaN(candidate.ControlPct.Value) &&
                                 candidate.ControlPct.Value is >= 0 and <= 100
                ? candidate.ControlPct.Value
                : null;

            string displayName = string.IsNullOrWhiteSpace(candidate.Name) ? "Fan" : candidate.Name;
            if (rpm >= 1)
            {
                seenActiveIds.Add(candidate.Id);
            }

            valid.Add((candidate.Id, displayName, rpm, controlPct));
        }

        var result = new List<FanInfo>();
        foreach (var fan in valid)
        {
            if (fan.Rpm >= 1 || seenActiveIds.Contains(fan.Id))
            {
                result.Add(new FanInfo(fan.Name, fan.Rpm, fan.ControlPct));
            }
        }

        if (result.Count > 0)
        {
            return result;
        }

        foreach (var fan in valid)
        {
            if (IsPrimaryFanName(fan.Name))
            {
                result.Add(new FanInfo(fan.Name, fan.Rpm, fan.ControlPct));
                if (result.Count >= 2)
                {
                    break;
                }
            }
        }

        return result;
    }

    private static bool IsPrimaryFanName(string name)
    {
        return name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("System", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Fan #1", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Fan 1", StringComparison.OrdinalIgnoreCase);
    }

    private static double? FindValidSensor(
        IReadOnlyList<SensorReading> sensors,
        string kind,
        IReadOnlyList<string> preferredNames,
        double minValid,
        double maxValid)
    {
        foreach (string preferred in preferredNames)
        {
            foreach (SensorReading sensor in sensors)
            {
                if (IsValidSensor(sensor, kind, minValid, maxValid) &&
                    string.Equals(sensor.Name, preferred, StringComparison.OrdinalIgnoreCase))
                {
                    return sensor.Value!.Value;
                }
            }
        }

        return null;
    }

    private static bool IsValidSensor(SensorReading sensor, string kind, double minValid, double maxValid)
    {
        if (!string.Equals(sensor.SensorKind, kind, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!sensor.Value.HasValue || float.IsNaN(sensor.Value.Value) || float.IsInfinity(sensor.Value.Value))
        {
            return false;
        }

        double v = sensor.Value.Value;
        return v >= minValid && v <= maxValid;
    }
}

using System.Globalization;
using TaskbarMonitor.Core.Models;

namespace TaskbarMonitor.Core.Formatting;

/// <summary>
/// Formats hardware metrics for compact taskbar display and detailed hover tooltips.
/// </summary>
public static class MetricFormatter
{
    private const double BytesPerKb = 1024.0;
    private const double BytesPerMb = 1024.0 * 1024.0;

    public static string FormatSpeed(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec < 0)
        {
            bytesPerSec = 0;
        }

        if (bytesPerSec < BytesPerMb)
        {
            double kb = bytesPerSec / BytesPerKb;
            return kb < 100.0
                ? string.Create(CultureInfo.InvariantCulture, $"{kb:0.0} KB/s")
                : string.Create(CultureInfo.InvariantCulture, $"{kb:0} KB/s");
        }

        double mb = bytesPerSec / BytesPerMb;
        if (mb < 10.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb:0.00} MB/s");
        }

        return mb < 100.0
            ? string.Create(CultureInfo.InvariantCulture, $"{mb:0.0} MB/s")
            : string.Create(CultureInfo.InvariantCulture, $"{mb:0} MB/s");
    }

    public static string FormatPercent(double? percent)
    {
        if (!percent.HasValue || double.IsNaN(percent.Value) || double.IsInfinity(percent.Value))
        {
            return "--%";
        }

        double clamped = Math.Clamp(Math.Round(percent.Value), 0, 100);
        return string.Create(CultureInfo.InvariantCulture, $"{clamped:0}%");
    }

    public static string FormatPercentFixed(double? percent)
    {
        return FormatPercent(percent).PadLeft(4);
    }

    public static string FormatTemp(double? tempC)
    {
        if (!tempC.HasValue || double.IsNaN(tempC.Value) || double.IsInfinity(tempC.Value))
        {
            return "--°C";
        }

        double rounded = Math.Round(tempC.Value);
        return string.Create(CultureInfo.InvariantCulture, $"{rounded:0}°C");
    }

    public static string FormatTotalBytes(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unitIndex = 0;

        while (value >= 1024.0 && unitIndex < units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        if (unitIndex == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value:0} {units[unitIndex]}");
        }

        return value >= 100.0
            ? string.Create(CultureInfo.InvariantCulture, $"{value:0} {units[unitIndex]}")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.00} {units[unitIndex]}");
    }

    public static string FormatBatteryPower(double? watts, BatteryChargeStatus status)
    {
        return status switch
        {
            BatteryChargeStatus.Charging => watts.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $"+{watts.Value:0.0} W")
                : "Charging",
            BatteryChargeStatus.Discharging => watts.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $"-{watts.Value:0.0} W")
                : "On Battery",
            BatteryChargeStatus.PluggedInIdle => "0.0 W (AC Direct)",
            _ => "-- W"
        };
    }

    public static string? FormatDurationSeconds(int? seconds)
    {
        if (!seconds.HasValue || seconds.Value <= 0)
        {
            return null;
        }

        int totalMinutes = Math.Max(1, seconds.Value / 60);
        int hours = totalMinutes / 60;
        int minutes = totalMinutes % 60;

        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}h {minutes}m")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}m");
    }

    public static string FormatFanSpeed(FanInfo fan)
    {
        if (fan.Rpm <= 0)
        {
            return "0 RPM (Idle)";
        }

        string rpmText = string.Create(CultureInfo.InvariantCulture, $"{fan.Rpm:N0} RPM");
        return fan.ControlPercent.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{rpmText} ({fan.ControlPercent.Value:0}%)")
            : rpmText;
    }

    public static string FormatWattsShort(double? watts)
    {
        if (!watts.HasValue || double.IsNaN(watts.Value) || double.IsInfinity(watts.Value) || watts.Value < 0)
        {
            return "--W";
        }

        return watts.Value < 10.0
            ? string.Create(CultureInfo.InvariantCulture, $"{watts.Value:0.0}W")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(watts.Value):0}W");
    }

    public static IReadOnlyList<TooltipSection> BuildTooltipSections(HardwareSnapshot snapshot)
    {
        var sections = new List<TooltipSection>(8);

        // 1. CPU
        string cpuLine = $"Load: {FormatPercent(snapshot.CpuUsagePercent)}   •   Temp: {FormatTemp(snapshot.CpuTempC)}";
        if (snapshot.CpuPowerWatts.HasValue)
        {
            cpuLine += string.Create(CultureInfo.InvariantCulture, $"   •   Power: {snapshot.CpuPowerWatts.Value:0.0} W");
        }

        var cpuLines = new List<TooltipLine>(2)
        {
            new(
                cpuLine,
                MaxSeverity(
                    ThresholdEvaluator.EvaluateLoad(snapshot.CpuUsagePercent),
                    ThresholdEvaluator.EvaluateTemperature(snapshot.CpuTempC)))
        };
        if (!snapshot.PawnIoInstalled && !snapshot.CpuTempC.HasValue)
        {
            cpuLines.Add(new TooltipLine("Install PawnIO driver via menu to read CPU temp.", SeverityLevel.Normal, IsMuted: true));
        }

        sections.Add(new TooltipSection("CPU", snapshot.CpuName, cpuLines));

        // 2. GPU
        string gpuLineText = $"Load: {FormatPercent(snapshot.GpuUsagePercent)}   •   Temp: {FormatTemp(snapshot.GpuTempC)}";
        if (snapshot.GpuPowerWatts.HasValue)
        {
            gpuLineText += string.Create(CultureInfo.InvariantCulture, $"   •   Power: {snapshot.GpuPowerWatts.Value:0.0} W");
        }

        if (snapshot.GpuMemoryUsedMb.HasValue && snapshot.GpuMemoryTotalMb is > 0)
        {
            gpuLineText += string.Create(
                CultureInfo.InvariantCulture,
                $"   •   VRAM: {snapshot.GpuMemoryUsedMb.Value / 1024.0:0.0}/{snapshot.GpuMemoryTotalMb.Value / 1024.0:0.0} GB");
        }

        sections.Add(new TooltipSection(
            "GPU",
            snapshot.GpuName,
            [
                new TooltipLine(
                    gpuLineText,
                    MaxSeverity(
                        ThresholdEvaluator.EvaluateLoad(snapshot.GpuUsagePercent),
                        ThresholdEvaluator.EvaluateTemperature(snapshot.GpuTempC)))
            ]));

        // 3. System Power
        sections.Add(BuildSystemPowerSection(snapshot.SystemPower));

        // 4. Memory
        sections.Add(new TooltipSection(
            "Memory",
            null,
            [
                new TooltipLine(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{FormatPercent(snapshot.RamUsagePercent)} used   ({snapshot.RamUsedGb:0.0} / {snapshot.RamTotalGb:0.0} GB)"),
                    ThresholdEvaluator.EvaluateLoad(snapshot.RamUsagePercent))
            ]));

        // 4. Storage (SSD / NVMe + Logical Volumes)
        var storageLines = new List<TooltipLine>();
        foreach (StorageDriveInfo drive in snapshot.StorageDrives.Take(4))
        {
            string readText = drive.ReadBytesPerSec.HasValue ? FormatSpeed(drive.ReadBytesPerSec.Value) : "-- KB/s";
            string writeText = drive.WriteBytesPerSec.HasValue ? FormatSpeed(drive.WriteBytesPerSec.Value) : "-- KB/s";
            string stats = $"R: {readText}   •   W: {writeText}   •   Temp: {FormatTemp(drive.TemperatureC)}";
            if (drive.RemainingLifePercent.HasValue)
            {
                stats += string.Create(CultureInfo.InvariantCulture, $"   •   Health: {drive.RemainingLifePercent.Value:0}%");
            }

            storageLines.Add(new TooltipLine(drive.Name, SeverityLevel.Normal, IsMuted: true));
            storageLines.Add(new TooltipLine(stats, ThresholdEvaluator.EvaluateStorageTemperature(drive.TemperatureC)));
        }

        if (snapshot.LogicalVolumes.Count > 0)
        {
            string volumesText = string.Join(
                "   •   ",
                snapshot.LogicalVolumes.Take(4).Select(v =>
                    string.Create(CultureInfo.InvariantCulture, $"{v.Name} {v.FreeGb:0}/{v.TotalGb:0} GB free")));
            storageLines.Add(new TooltipLine($"Volumes: {volumesText}", SeverityLevel.Normal, IsMuted: true));
        }

        if (storageLines.Count == 0)
        {
            storageLines.Add(new TooltipLine("No storage telemetry available", SeverityLevel.Normal, IsMuted: true));
        }

        sections.Add(new TooltipSection("Storage", null, storageLines));

        // 5. Battery
        BatteryInfo? bat = snapshot.Battery;
        if (bat is null || bat.Status == BatteryChargeStatus.NoBattery)
        {
            sections.Add(new TooltipSection(
                "Battery",
                "AC Power",
                [new TooltipLine("No battery detected", SeverityLevel.Normal, IsMuted: true)]));
        }
        else
        {
            string batSubtitle = bat.Status switch
            {
                BatteryChargeStatus.Charging => "Charging",
                BatteryChargeStatus.Discharging => "Discharging",
                BatteryChargeStatus.PluggedInIdle => "Plugged In",
                _ => "Battery"
            };

            string batLine = $"{FormatPercent(bat.ChargePercent)}   •   {FormatBatteryPower(bat.PowerWatts, bat.Status)}";
            if (bat.Status == BatteryChargeStatus.Discharging)
            {
                string? eta = FormatDurationSeconds(bat.EstimatedRemainingSeconds);
                if (!string.IsNullOrEmpty(eta))
                {
                    batLine += $"   •   ~{eta} left";
                }
            }

            if (bat.VoltageVolts.HasValue)
            {
                batLine += string.Create(CultureInfo.InvariantCulture, $"   •   {bat.VoltageVolts.Value:0.00} V");
            }

            if (bat.HealthPercent.HasValue)
            {
                batLine += string.Create(CultureInfo.InvariantCulture, $"   •   Health: {bat.HealthPercent.Value:0}%");
            }

            if (bat.CycleCount is > 0)
            {
                batLine += string.Create(CultureInfo.InvariantCulture, $"   •   Cycles: {bat.CycleCount.Value}");
            }

            sections.Add(new TooltipSection(
                "Battery",
                batSubtitle,
                [new TooltipLine(batLine, ThresholdEvaluator.EvaluateBatteryLevel(bat.ChargePercent, bat.Status))]));
        }

        // 6. Cooling Fans
        var fanLines = new List<TooltipLine>();
        if (snapshot.Fans.Count > 0)
        {
            var capped = snapshot.Fans.Take(6).ToList();
            for (int i = 0; i < capped.Count; i += 2)
            {
                string pair = i + 1 < capped.Count
                    ? $"{capped[i].Name}: {FormatFanSpeed(capped[i])}   •   {capped[i + 1].Name}: {FormatFanSpeed(capped[i + 1])}"
                    : $"{capped[i].Name}: {FormatFanSpeed(capped[i])}";
                fanLines.Add(new TooltipLine(pair));
            }
        }
        else
        {
            string fallbackText = !snapshot.PawnIoInstalled
                ? "No fan sensors found (PawnIO driver may be required)"
                : "Not exposed by system firmware";
            fanLines.Add(new TooltipLine(fallbackText, SeverityLevel.Normal, IsMuted: true));
        }

        sections.Add(new TooltipSection("Cooling Fans", null, fanLines));

        // 7. Network
        sections.Add(new TooltipSection(
            "Network",
            snapshot.ActiveNetworkLabel,
            [
                new TooltipLine($"↑ {FormatSpeed(snapshot.UploadBytesPerSec)}   •   ↓ {FormatSpeed(snapshot.DownloadBytesPerSec)}"),
                new TooltipLine(
                    $"Session: ↑ {FormatTotalBytes(snapshot.SessionUploadBytes)}   •   ↓ {FormatTotalBytes(snapshot.SessionDownloadBytes)}",
                    SeverityLevel.Normal,
                    IsMuted: true)
            ]));

        return sections;
    }

    public static IReadOnlyList<string> BuildTooltipLines(HardwareSnapshot snapshot)
    {
        IReadOnlyList<TooltipSection> sections = BuildTooltipSections(snapshot);
        var lines = new List<string>(sections.Count * 3);

        foreach (TooltipSection section in sections)
        {
            lines.Add(string.IsNullOrWhiteSpace(section.Subtitle)
                ? section.Title
                : $"{section.Title}: {section.Subtitle}");

            foreach (TooltipLine line in section.Lines)
            {
                lines.Add($"  {line.Text}");
            }
        }

        return lines;
    }

    private static TooltipSection BuildSystemPowerSection(SystemPowerInfo? power)
    {
        if (power is null || power.Source == SystemPowerSource.Unavailable || !power.TotalWatts.HasValue)
        {
            return new TooltipSection(
                "System Power",
                null,
                [new TooltipLine("Power telemetry unavailable", SeverityLevel.Normal, IsMuted: true)]);
        }

        string? subtitle = power.Source switch
        {
            SystemPowerSource.BatteryWholeSystem => "Whole System (Battery)",
            SystemPowerSource.AcComputePlusCharge => "AC (Compute + Charge)",
            SystemPowerSource.AcComputeOnly => BuildComputeOnlySubtitle(power),
            _ => null
        };

        var parts = new List<string>(5)
        {
            string.Create(CultureInfo.InvariantCulture, $"Total: {power.TotalWatts.Value:0.0} W")
        };

        if (power.Source == SystemPowerSource.AcComputePlusCharge)
        {
            if (power.ComputeWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"Compute: {power.ComputeWatts.Value:0.0} W"));
            }

            if (power.BatteryChargeWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"Charge: +{power.BatteryChargeWatts.Value:0.0} W"));
            }
        }
        else
        {
            if (power.CpuWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"CPU: {power.CpuWatts.Value:0.0} W"));
            }

            if (power.GpuWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"GPU: {power.GpuWatts.Value:0.0} W"));
            }

            if (power.DramWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"DRAM: {power.DramWatts.Value:0.0} W"));
            }

            if (power.OtherSystemWatts.HasValue)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"Other: {power.OtherSystemWatts.Value:0.0} W"));
            }
        }

        return new TooltipSection(
            "System Power",
            subtitle,
            [new TooltipLine(string.Join("   •   ", parts))]);
    }

    private static string BuildComputeOnlySubtitle(SystemPowerInfo power)
    {
        var components = new List<string>(3);
        if (power.CpuWatts.HasValue)
        {
            components.Add("CPU");
        }

        if (power.GpuWatts.HasValue)
        {
            components.Add("GPU");
        }

        if (power.DramWatts.HasValue)
        {
            components.Add("DRAM");
        }

        return components.Count > 0 ? string.Join(" + ", components) : "Compute";
    }

    private static SeverityLevel MaxSeverity(SeverityLevel a, SeverityLevel b) =>
        a >= b ? a : b;
}

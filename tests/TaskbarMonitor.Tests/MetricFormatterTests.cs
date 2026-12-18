using TaskbarMonitor.Core.Formatting;
using TaskbarMonitor.Core.Models;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class MetricFormatterTests
{
    [Theory]
    [InlineData(0, "0.0 KB/s")]
    [InlineData(-500, "0.0 KB/s")]
    [InlineData(double.NaN, "0.0 KB/s")]
    [InlineData(double.PositiveInfinity, "0.0 KB/s")]
    [InlineData(46_285, "45.2 KB/s")]
    [InlineData(102_400, "100 KB/s")]
    [InlineData(831_488, "812 KB/s")]
    [InlineData(1_048_576, "1.00 MB/s")]
    [InlineData(2_569_011, "2.45 MB/s")]
    [InlineData(44_879_053, "42.8 MB/s")]
    [InlineData(131_072_000, "125 MB/s")]
    public void FormatSpeed_HandlesAllThresholds(double bytesPerSec, string expected)
    {
        Assert.Equal(expected, MetricFormatter.FormatSpeed(bytesPerSec));
    }

    [Theory]
    [InlineData(null, "--%")]
    [InlineData(double.NaN, "--%")]
    [InlineData(-5.0, "0%")]
    [InlineData(42.4, "42%")]
    [InlineData(42.6, "43%")]
    [InlineData(105.0, "100%")]
    public void FormatPercent_HandlesNullAndClamping(double? pct, string expected)
    {
        Assert.Equal(expected, MetricFormatter.FormatPercent(pct));
    }

    [Theory]
    [InlineData(null, "--°C")]
    [InlineData(double.NaN, "--°C")]
    [InlineData(58.4, "58°C")]
    [InlineData(75.6, "76°C")]
    public void FormatTemp_HandlesNullAndRounding(double? tempC, string expected)
    {
        Assert.Equal(expected, MetricFormatter.FormatTemp(tempC));
    }

    [Theory]
    [InlineData(-10, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(2_048, "2.00 KB")]
    [InlineData(10_485_760, "10.00 MB")]
    [InlineData(1_610_612_736, "1.50 GB")]
    public void FormatTotalBytes_FormatsReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, MetricFormatter.FormatTotalBytes(bytes));
    }

    [Fact]
    public void BuildTooltipLines_IncludesPawnIoNoteWhenMissingAndNoCpuTemp()
    {
        var snapshot = new HardwareSnapshot
        {
            CpuName = "Intel Core i7-13700K",
            CpuUsagePercent = 24,
            CpuTempC = null,
            GpuName = "NVIDIA GeForce RTX 4070",
            GpuUsagePercent = 12,
            GpuTempC = 44,
            GpuMemoryUsedMb = 2048,
            GpuMemoryTotalMb = 12288,
            RamUsagePercent = 50,
            RamUsedGb = 16.0,
            RamTotalGb = 32.0,
            UploadBytesPerSec = 1024,
            DownloadBytesPerSec = 2048,
            SessionUploadBytes = 1_048_576,
            SessionDownloadBytes = 2_097_152,
            ActiveNetworkLabel = "Wi-Fi",
            PawnIoInstalled = false
        };

        IReadOnlyList<string> lines = MetricFormatter.BuildTooltipLines(snapshot);

        Assert.Contains(lines, l => l.Contains("PawnIO", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("VRAM: 2.0/12.0 GB", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("50% used   (16.0 / 32.0 GB)", StringComparison.Ordinal));
    }

    [Fact]
    public void FormatBatteryPower_AndDuration_AndFanSpeed_FormatCleanly()
    {
        Assert.Equal("+45.2 W", MetricFormatter.FormatBatteryPower(45.2, BatteryChargeStatus.Charging));
        Assert.Equal("-18.4 W", MetricFormatter.FormatBatteryPower(18.4, BatteryChargeStatus.Discharging));
        Assert.Equal("0.0 W (AC Direct)", MetricFormatter.FormatBatteryPower(0.0, BatteryChargeStatus.PluggedInIdle));
        Assert.Equal("-- W", MetricFormatter.FormatBatteryPower(null, BatteryChargeStatus.Unknown));

        Assert.Null(MetricFormatter.FormatDurationSeconds(null));
        Assert.Null(MetricFormatter.FormatDurationSeconds(0));
        Assert.Equal("42m", MetricFormatter.FormatDurationSeconds(42 * 60));
        Assert.Equal("2h 5m", MetricFormatter.FormatDurationSeconds(125 * 60));

        Assert.Equal("0 RPM (Idle)", MetricFormatter.FormatFanSpeed(new FanInfo("CPU Fan", 0)));
        Assert.Equal("2,450 RPM (55%)", MetricFormatter.FormatFanSpeed(new FanInfo("CPU Fan", 2450, 55)));

        Assert.Equal("--W", MetricFormatter.FormatWattsShort(null));
        Assert.Equal("--W", MetricFormatter.FormatWattsShort(-3));
        Assert.Equal("6.4W", MetricFormatter.FormatWattsShort(6.42));
        Assert.Equal("43W", MetricFormatter.FormatWattsShort(42.6));
    }

    [Fact]
    public void BuildTooltipSections_IncludesStorageBatteryAndFans()
    {
        var snapshot = new HardwareSnapshot
        {
            CpuName = "AMD Ryzen 7 7840HS",
            CpuUsagePercent = 30,
            CpuTempC = 62,
            CpuPowerWatts = 28.4,
            GpuName = "NVIDIA GeForce RTX 4060 Laptop GPU",
            GpuUsagePercent = 45,
            GpuTempC = 68,
            GpuPowerWatts = 55.2,
            GpuMemoryUsedMb = 2048,
            GpuMemoryTotalMb = 8192,
            SystemPower = new SystemPowerInfo(SystemPowerSource.AcComputeOnly, 85.6, 85.6, 28.4, 55.2, 2.0, null, null),
            RamUsagePercent = 60,
            RamUsedGb = 19.2,
            RamTotalGb = 32.0,
            StorageDrives =
            [
                new StorageDriveInfo("WD_BLACK SN850X 1TB", 66.0, 42_000_000, 12_500_000, 8.0, 99.0)
            ],
            LogicalVolumes =
            [
                new LogicalVolumeInfo("C:", 142.0, 475.0),
                new LogicalVolumeInfo("D:", 320.0, 931.0)
            ],
            Battery = new BatteryInfo(BatteryChargeStatus.Discharging, 15.0, 22.5, 94.0, 15.2, 5400, 85),
            Fans =
            [
                new FanInfo("CPU Fan", 2400),
                new FanInfo("GPU Fan", 2100)
            ],
            UploadBytesPerSec = 1024,
            DownloadBytesPerSec = 2048,
            SessionUploadBytes = 1024,
            SessionDownloadBytes = 2048,
            ActiveNetworkLabel = "Wi-Fi",
            PawnIoInstalled = true
        };

        IReadOnlyList<TooltipSection> sections = MetricFormatter.BuildTooltipSections(snapshot);

        Assert.Equal(8, sections.Count);
        TooltipSection cpu = sections.Single(s => s.Title == "CPU");
        Assert.Contains("Power: 28.4 W", cpu.Lines[0].Text);

        TooltipSection gpu = sections.Single(s => s.Title == "GPU");
        Assert.Contains("Power: 55.2 W", gpu.Lines[0].Text);

        TooltipSection sysPower = sections.Single(s => s.Title == "System Power");
        Assert.Equal("CPU + GPU + DRAM", sysPower.Subtitle);
        Assert.Contains("Total: 85.6 W", sysPower.Lines[0].Text);
        Assert.Contains("DRAM: 2.0 W", sysPower.Lines[0].Text);

        TooltipSection storage = sections.Single(s => s.Title == "Storage");
        Assert.Contains(storage.Lines, l => l.Text.Contains("66°C", StringComparison.Ordinal) && l.Severity == SeverityLevel.Warning);
        Assert.Contains(storage.Lines, l => l.Text.Contains("Health: 99%", StringComparison.Ordinal));
        Assert.Contains(storage.Lines, l => l.Text.Contains("C: 142/475 GB free", StringComparison.Ordinal));

        TooltipSection battery = sections.Single(s => s.Title == "Battery");
        Assert.Equal("Discharging", battery.Subtitle);
        Assert.Equal(SeverityLevel.Warning, battery.Lines[0].Severity);
        Assert.Contains("-22.5 W", battery.Lines[0].Text);
        Assert.Contains("~1h 30m left", battery.Lines[0].Text);
        Assert.Contains("15.20 V", battery.Lines[0].Text);
        Assert.Contains("Health: 94%", battery.Lines[0].Text);
        Assert.Contains("Cycles: 85", battery.Lines[0].Text);

        TooltipSection fans = sections.Single(s => s.Title == "Cooling Fans");
        Assert.Contains("CPU Fan: 2,400 RPM", fans.Lines[0].Text);
        Assert.Contains("GPU Fan: 2,100 RPM", fans.Lines[0].Text);
    }
}

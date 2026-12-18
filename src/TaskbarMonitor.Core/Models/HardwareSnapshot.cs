namespace TaskbarMonitor.Core.Models;

/// <summary>
/// Immutable telemetry snapshot captured on each 1-second polling cycle.
/// </summary>
public sealed record HardwareSnapshot
{
    public string CpuName { get; init; } = "CPU";
    public double? CpuUsagePercent { get; init; }
    public double? CpuTempC { get; init; }
    public double? CpuPowerWatts { get; init; }
    public double? CpuDramPowerWatts { get; init; }

    public string GpuName { get; init; } = "GPU";
    public double? GpuUsagePercent { get; init; }
    public double? GpuTempC { get; init; }
    public double? GpuPowerWatts { get; init; }
    public double? GpuMemoryUsedMb { get; init; }
    public double? GpuMemoryTotalMb { get; init; }

    public SystemPowerInfo? SystemPower { get; init; }

    public double? RamUsagePercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }

    public double UploadBytesPerSec { get; init; }
    public double DownloadBytesPerSec { get; init; }
    public long SessionUploadBytes { get; init; }
    public long SessionDownloadBytes { get; init; }
    public string ActiveNetworkLabel { get; init; } = "Auto";

    public IReadOnlyList<StorageDriveInfo> StorageDrives { get; init; } = [];
    public IReadOnlyList<LogicalVolumeInfo> LogicalVolumes { get; init; } = [];
    public BatteryInfo? Battery { get; init; }
    public IReadOnlyList<FanInfo> Fans { get; init; } = [];

    public bool PawnIoInstalled { get; init; }
    public bool CpuTempFromWmiFallback { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    public static HardwareSnapshot Empty { get; } = new();
}

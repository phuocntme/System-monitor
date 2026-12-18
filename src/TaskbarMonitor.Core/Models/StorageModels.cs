namespace TaskbarMonitor.Core.Models;

public sealed record StorageDriveInfo(
    string Name,
    double? TemperatureC,
    double? ReadBytesPerSec,
    double? WriteBytesPerSec,
    double? ActivityPercent,
    double? RemainingLifePercent);

public sealed record LogicalVolumeInfo(
    string Name,
    double FreeGb,
    double TotalGb);

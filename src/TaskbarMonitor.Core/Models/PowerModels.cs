namespace TaskbarMonitor.Core.Models;

public enum SystemPowerSource
{
    Unavailable = 0,
    BatteryWholeSystem = 1,
    AcComputeOnly = 2,
    AcComputePlusCharge = 3
}

public sealed record SystemPowerInfo(
    SystemPowerSource Source,
    double? TotalWatts,
    double? ComputeWatts,
    double? CpuWatts,
    double? GpuWatts,
    double? DramWatts,
    double? BatteryChargeWatts,
    double? OtherSystemWatts);

namespace TaskbarMonitor.Core.Models;

public enum BatteryChargeStatus
{
    Unknown = 0,
    NoBattery = 1,
    Charging = 2,
    Discharging = 3,
    PluggedInIdle = 4
}

public sealed record BatteryInfo(
    BatteryChargeStatus Status,
    double? ChargePercent,
    double? PowerWatts,
    double? HealthPercent,
    double? VoltageVolts,
    int? EstimatedRemainingSeconds,
    int? CycleCount = null);

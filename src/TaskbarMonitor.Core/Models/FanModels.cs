namespace TaskbarMonitor.Core.Models;

public sealed record FanInfo(
    string Name,
    int Rpm,
    double? ControlPercent = null);

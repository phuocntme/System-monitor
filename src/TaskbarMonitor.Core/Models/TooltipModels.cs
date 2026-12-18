namespace TaskbarMonitor.Core.Models;

public sealed record TooltipLine(
    string Text,
    SeverityLevel Severity = SeverityLevel.Normal,
    bool IsMuted = false);

public sealed record TooltipSection(
    string Title,
    string? Subtitle,
    IReadOnlyList<TooltipLine> Lines);

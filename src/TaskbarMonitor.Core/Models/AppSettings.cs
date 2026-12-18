namespace TaskbarMonitor.Core.Models;

/// <summary>
/// Persisted user preferences for TaskbarMonitor.
/// </summary>
public sealed class AppSettings
{
    public bool ShowCpu { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowNetwork { get; set; } = true;
    public bool ShowRam { get; set; } = false;
    public bool ShowPower { get; set; } = false;

    /// <summary>
    /// Selected GPU hardware identifier, or null for automatic discrete GPU preference.
    /// </summary>
    public string? SelectedGpuId { get; set; }

    /// <summary>
    /// Selected network adapter identifier, or null to sum all connected physical adapters.
    /// </summary>
    public string? SelectedNetworkAdapterId { get; set; }

    public bool HideInFullscreen { get; set; } = true;

    public TextSizePreset TextSize { get; set; } = TextSizePreset.Normal;

    private int _horizontalOffsetPx;

    /// <summary>
    /// Fine-tune horizontal offset (in pixels) relative to the System Tray left edge.
    /// </summary>
    public int HorizontalOffsetPx
    {
        get => _horizontalOffsetPx;
        set => _horizontalOffsetPx = Math.Clamp(value, -500, 500);
    }

    /// <summary>
    /// Guarantees that at least one metric remains visible on the taskbar overlay.
    /// </summary>
    public void EnsureAtLeastOneMetricVisible()
    {
        if (!ShowCpu && !ShowGpu && !ShowNetwork && !ShowRam && !ShowPower)
        {
            ShowNetwork = true;
            ShowCpu = true;
        }
    }

    public int VisibleMetricCount =>
        (ShowCpu ? 1 : 0) +
        (ShowGpu ? 1 : 0) +
        (ShowNetwork ? 1 : 0) +
        (ShowRam ? 1 : 0) +
        (ShowPower ? 1 : 0);
}

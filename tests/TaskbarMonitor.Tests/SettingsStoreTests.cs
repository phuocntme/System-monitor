using TaskbarMonitor.Core.Models;
using TaskbarMonitor.Core.Storage;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "TaskbarMonitorTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaults()
    {
        var store = new SettingsStore(Path.Combine(_tempDir, "settings.json"));
        AppSettings settings = store.Load();

        Assert.True(settings.ShowCpu);
        Assert.True(settings.ShowGpu);
        Assert.True(settings.ShowNetwork);
        Assert.False(settings.ShowRam);
        Assert.True(settings.HideInFullscreen);
        Assert.Equal(TextSizePreset.Normal, settings.TextSize);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllProperties()
    {
        string path = Path.Combine(_tempDir, "settings.json");
        var store = new SettingsStore(path);

        var input = new AppSettings
        {
            ShowCpu = true,
            ShowGpu = false,
            ShowNetwork = true,
            ShowRam = true,
            SelectedGpuId = "/gpu-nvidia/0",
            SelectedNetworkAdapterId = "adapter-guid",
            HideInFullscreen = false,
            TextSize = TextSizePreset.Large,
            HorizontalOffsetPx = 24
        };

        store.Save(input);
        AppSettings output = store.Load();

        Assert.True(output.ShowCpu);
        Assert.False(output.ShowGpu);
        Assert.True(output.ShowNetwork);
        Assert.True(output.ShowRam);
        Assert.Equal("/gpu-nvidia/0", output.SelectedGpuId);
        Assert.Equal("adapter-guid", output.SelectedNetworkAdapterId);
        Assert.False(output.HideInFullscreen);
        Assert.Equal(TextSizePreset.Large, output.TextSize);
        Assert.Equal(24, output.HorizontalOffsetPx);
    }

    [Fact]
    public void Load_WhenCorruptJson_RecoversSafely()
    {
        Directory.CreateDirectory(_tempDir);
        string path = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(path, "{ broken json !!!");

        var store = new SettingsStore(path);
        AppSettings settings = store.Load();

        Assert.True(settings.ShowCpu);
        Assert.True(settings.VisibleMetricCount >= 1);
    }

    [Fact]
    public void EnsureAtLeastOneMetricVisible_PreventsAllHidden()
    {
        var settings = new AppSettings
        {
            ShowCpu = false,
            ShowGpu = false,
            ShowNetwork = false,
            ShowRam = false
        };

        settings.EnsureAtLeastOneMetricVisible();
        Assert.True(settings.VisibleMetricCount >= 1);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}

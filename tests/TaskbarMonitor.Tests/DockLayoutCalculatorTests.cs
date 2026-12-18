using TaskbarMonitor.Core.Logic;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class DockLayoutCalculatorTests
{
    [Fact]
    public void CalculateDockBounds_PositionsLeftOfTrayAndCentersVertically()
    {
        var taskbar = new IntRect(0, 1032, 1920, 1080);
        var tray = new IntRect(1680, 1032, 1920, 1080);

        IntRect bounds = DockLayoutCalculator.CalculateDockBounds(taskbar, tray, 220, 40, 6, 0);

        Assert.Equal(1680 - 220 - 6, bounds.Left);
        Assert.Equal(1680 - 6, bounds.Right);
        Assert.Equal(1032 + 4, bounds.Top);
        Assert.Equal(40, bounds.Height);
    }

    [Fact]
    public void CalculateDockBounds_ClampsWithinTaskbarLeftEdge()
    {
        var taskbar = new IntRect(0, 1032, 400, 1080);
        var tray = new IntRect(150, 1032, 400, 1080);

        IntRect bounds = DockLayoutCalculator.CalculateDockBounds(taskbar, tray, 220, 40, 6, 0);

        Assert.Equal(6, bounds.Left);
        Assert.Equal(226, bounds.Right);
    }

    [Fact]
    public void IsTaskbarHidden_DetectsAutoHiddenOffScreenTaskbar()
    {
        var monitor = new IntRect(0, 0, 1920, 1080);
        var visibleTaskbar = new IntRect(0, 1032, 1920, 1080);
        var autoHiddenTaskbar = new IntRect(0, 1078, 1920, 1126);

        Assert.False(DockLayoutCalculator.IsTaskbarHidden(visibleTaskbar, monitor));
        Assert.True(DockLayoutCalculator.IsTaskbarHidden(autoHiddenTaskbar, monitor));
    }

    [Fact]
    public void IsWindowCoveringMonitor_DetectsFullscreenApp()
    {
        var monitor = new IntRect(0, 0, 1920, 1080);
        var fullscreen = new IntRect(0, 0, 1920, 1080);
        var normalWindow = new IntRect(100, 100, 1400, 900);

        Assert.True(DockLayoutCalculator.IsWindowCoveringMonitor(fullscreen, monitor));
        Assert.False(DockLayoutCalculator.IsWindowCoveringMonitor(normalWindow, monitor));
    }
}

using System.Diagnostics;
using TaskbarMonitor.Core.Logic;
using TaskbarMonitor.Core.Models;
using TaskbarMonitor.Core.Storage;
using TaskbarMonitor.Native;
using TaskbarMonitor.Services;

namespace TaskbarMonitor.UI;

internal sealed class MonitorApplicationContext : ApplicationContext
{
    private const int DockMarginPx = 6;

    private readonly SettingsStore _settingsStore = new();
    private readonly AppSettings _settings;
    private readonly HardwareMonitorService _hardwareService = new();
    private readonly AutoStartService _autoStartService = new();
    private readonly TaskbarTracker _taskbarTracker = new();

    private readonly TaskbarOverlayForm _overlay;
    private readonly DetailsTooltipForm _tooltip;
    private readonly Icon _trayIconBitmap;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _contextMenu;

    private readonly ToolStripMenuItem _showRamQuickItem;
    private readonly ToolStripMenuItem _showPowerQuickItem;
    private readonly ToolStripMenuItem _showCpuItem;
    private readonly ToolStripMenuItem _showGpuItem;
    private readonly ToolStripMenuItem _showNetItem;
    private readonly ToolStripMenuItem _showRamSubItem;
    private readonly ToolStripMenuItem _showPowerSubItem;
    private readonly ToolStripMenuItem _textSizeMenu;
    private readonly ToolStripMenuItem _gpuMenu;
    private readonly ToolStripMenuItem _networkMenu;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private readonly ToolStripMenuItem _hideFullscreenItem;
    private readonly ToolStripMenuItem _installPawnIoItem;

    private readonly System.Windows.Forms.Timer _positionTimer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _samplingTask;

    private HardwareSnapshot _latestSnapshot = HardwareSnapshot.Empty;
    private TaskbarState _lastTaskbarState;
    private bool _isLightTheme;
    private bool _isHovered;
    private int _isHoveredFlag;
    private bool _disposed;

    public MonitorApplicationContext()
    {
        _settings = _settingsStore.Load();
        _isLightTheme = ThemeDetector.IsTaskbarLightTheme();

        _overlay = new TaskbarOverlayForm();
        _tooltip = new DetailsTooltipForm();
        _trayIconBitmap = TrayIconFactory.CreateMonitorIcon();

        _showRamQuickItem = new ToolStripMenuItem("Show RAM (%)");
        _showRamQuickItem.Click += (_, _) => ToggleMetric(s => s.ShowRam = !s.ShowRam);

        _showPowerQuickItem = new ToolStripMenuItem("Show Power (W)");
        _showPowerQuickItem.Click += (_, _) => ToggleMetric(s => s.ShowPower = !s.ShowPower);

        _showCpuItem = new ToolStripMenuItem("CPU");
        _showCpuItem.Click += (_, _) => ToggleMetric(s => s.ShowCpu = !s.ShowCpu);

        _showGpuItem = new ToolStripMenuItem("GPU");
        _showGpuItem.Click += (_, _) => ToggleMetric(s => s.ShowGpu = !s.ShowGpu);

        _showNetItem = new ToolStripMenuItem("Network");
        _showNetItem.Click += (_, _) => ToggleMetric(s => s.ShowNetwork = !s.ShowNetwork);

        _showRamSubItem = new ToolStripMenuItem("RAM (%)");
        _showRamSubItem.Click += (_, _) => ToggleMetric(s => s.ShowRam = !s.ShowRam);

        _showPowerSubItem = new ToolStripMenuItem("Power (W)");
        _showPowerSubItem.Click += (_, _) => ToggleMetric(s => s.ShowPower = !s.ShowPower);

        var metricsMenu = new ToolStripMenuItem("Metrics");
        metricsMenu.DropDownItems.AddRange([_showCpuItem, _showGpuItem, _showNetItem, _showRamSubItem, _showPowerSubItem]);

        _textSizeMenu = new ToolStripMenuItem("Text Size");

        _gpuMenu = new ToolStripMenuItem("GPU");
        _networkMenu = new ToolStripMenuItem("Network Adapter");

        _startWithWindowsItem = new ToolStripMenuItem("Start with Windows");
        _startWithWindowsItem.Click += OnToggleStartWithWindows;

        _hideFullscreenItem = new ToolStripMenuItem("Hide in Fullscreen");
        _hideFullscreenItem.Click += (_, _) =>
        {
            _settings.HideInFullscreen = !_settings.HideInFullscreen;
            _settingsStore.Save(_settings);
            SyncTaskbarPosition(forceRedraw: false);
        };

        var openTaskMgrItem = new ToolStripMenuItem("Open Task Manager");
        openTaskMgrItem.Click += (_, _) => LaunchProcess("taskmgr.exe");

        var refreshItem = new ToolStripMenuItem("Refresh Sensors && Position");
        refreshItem.Click += (_, _) =>
        {
            _hardwareService.RefreshHardware();
            _isLightTheme = ThemeDetector.IsTaskbarLightTheme();
            SyncTaskbarPosition(forceRedraw: true);
        };

        _installPawnIoItem = new ToolStripMenuItem("Install PawnIO Driver (for CPU Temp)...");
        _installPawnIoItem.Click += OnInstallPawnIoClick;

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitThread();

        _contextMenu = new ContextMenuStrip();
        _contextMenu.Items.AddRange(
        [
            _showRamQuickItem,
            _showPowerQuickItem,
            metricsMenu,
            _textSizeMenu,
            _gpuMenu,
            _networkMenu,
            new ToolStripSeparator(),
            _startWithWindowsItem,
            _hideFullscreenItem,
            new ToolStripSeparator(),
            openTaskMgrItem,
            refreshItem,
            _installPawnIoItem,
            new ToolStripSeparator(),
            exitItem
        ]);
        _contextMenu.Opening += (_, _) => PopulateMenuState();

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIconBitmap,
            Text = "TaskbarMonitor",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => LaunchProcess("taskmgr.exe");

        _overlay.ThemeChanged += (_, _) =>
        {
            _isLightTheme = ThemeDetector.IsTaskbarLightTheme();
            _overlay.UpdateTheme(_isLightTheme);
        };
        _overlay.TaskbarRecreated += (_, _) => SyncTaskbarPosition(forceRedraw: true);
        _overlay.DpiUpdated += (_, _) => SyncTaskbarPosition(forceRedraw: true);
        _overlay.HoverChanged += OnOverlayHoverChanged;
        _overlay.ContextMenuRequested += (_, point) => _contextMenu.Show(point);

        _positionTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _positionTimer.Tick += (_, _) => SyncTaskbarPosition(forceRedraw: false);
        _positionTimer.Start();

        // Prime initial snapshot & taskbar placement synchronously before entering loop.
        _latestSnapshot = _hardwareService.Sample(_settings);
        _overlay.UpdateData(_latestSnapshot, _settings, _isLightTheme);
        SyncTaskbarPosition(forceRedraw: true);

        _samplingTask = Task.Run(() => RunSamplingLoopAsync(_cts.Token));
    }

    private async Task RunSamplingLoopAsync(CancellationToken token)
    {
        using var periodic = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await periodic.WaitForNextTickAsync(token))
            {
                bool hovered = Volatile.Read(ref _isHoveredFlag) != 0;
                HardwareSnapshot snapshot = _hardwareService.Sample(_settings, forceExtended: hovered);
                if (token.IsCancellationRequested || !_overlay.IsHandleCreated || _overlay.IsDisposed)
                {
                    break;
                }

                try
                {
                    _overlay.BeginInvoke(() => ApplySnapshotOnUiThread(snapshot));
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }

    private void ApplySnapshotOnUiThread(HardwareSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        _latestSnapshot = snapshot;
        _overlay.UpdateData(snapshot, _settings, _isLightTheme);
        SyncTaskbarPosition(forceRedraw: false);

        if (_isHovered && _overlay.Visible)
        {
            uint dpi = _lastTaskbarState.Dpi == 0 ? 96 : _lastTaskbarState.Dpi;
            _tooltip.UpdateContent(snapshot, _isLightTheme, dpi);
            _tooltip.ShowAnchoredAbove(
                IntRect.FromXywh(_overlay.Left, _overlay.Top, _overlay.Width, _overlay.Height),
                _lastTaskbarState.MonitorRect);
        }
    }

    private void SyncTaskbarPosition(bool forceRedraw)
    {
        if (_disposed)
        {
            return;
        }

        TaskbarState state = _taskbarTracker.Probe(
            _settings.HideInFullscreen,
            _overlay.IsHandleCreated ? _overlay.Handle : IntPtr.Zero,
            _tooltip.IsHandleCreated ? _tooltip.Handle : IntPtr.Zero);

        _lastTaskbarState = state;

        if (!state.IsValid || !state.ShouldShow)
        {
            if (_overlay.Visible)
            {
                _overlay.Hide();
            }

            if (_tooltip.Visible)
            {
                _tooltip.Hide();
            }

            return;
        }

        _overlay.UpdateLayoutMetrics(state.Dpi, state.TaskbarRect.Height);
        Size widgetSize = _overlay.CurrentPixelSize;
        float scale = state.Dpi / 96f;
        int marginPx = (int)Math.Round(DockMarginPx * scale);

        IntRect dockBounds = DockLayoutCalculator.CalculateDockBounds(
            state.TaskbarRect,
            state.TrayRect,
            widgetSize.Width,
            widgetSize.Height,
            marginPx,
            _settings.HorizontalOffsetPx);

        if (!_overlay.Visible)
        {
            _overlay.Location = new Point(dockBounds.Left, dockBounds.Top);
            _overlay.Show();
            _overlay.UpdateData(_latestSnapshot, _settings, _isLightTheme);
            _overlay.EnsureTopMost();
            return;
        }

        if (forceRedraw)
        {
            _overlay.UpdateData(_latestSnapshot, _settings, _isLightTheme);
        }

        _overlay.SetPositionOnly(dockBounds.Left, dockBounds.Top);

        if (_taskbarTracker.IsOverlayBehindTaskbar(_overlay.Handle, state.TaskbarHwnd))
        {
            _overlay.EnsureTopMost();
        }
    }

    private void OnOverlayHoverChanged(object? sender, bool hovered)
    {
        _isHovered = hovered;
        Volatile.Write(ref _isHoveredFlag, hovered ? 1 : 0);
        if (!hovered || !_overlay.Visible || !_lastTaskbarState.IsValid)
        {
            _tooltip.Hide();
            return;
        }

        uint dpi = _lastTaskbarState.Dpi == 0 ? 96 : _lastTaskbarState.Dpi;
        _tooltip.UpdateContent(_latestSnapshot, _isLightTheme, dpi);
        _tooltip.ShowAnchoredAbove(
            IntRect.FromXywh(_overlay.Left, _overlay.Top, _overlay.Width, _overlay.Height),
            _lastTaskbarState.MonitorRect);

        // Immediately refresh extended sensors (SSD R/W, Battery W, Fan RPM) on hover open.
        _ = Task.Run(() =>
        {
            if (_disposed || _cts.IsCancellationRequested)
            {
                return;
            }

            HardwareSnapshot snapshot = _hardwareService.Sample(_settings, forceExtended: true);
            if (_disposed || _cts.IsCancellationRequested || !_overlay.IsHandleCreated || _overlay.IsDisposed)
            {
                return;
            }

            try
            {
                _overlay.BeginInvoke(() => ApplySnapshotOnUiThread(snapshot));
            }
            catch
            {
                // Ignore shutdown race.
            }
        });
    }

    private void ToggleMetric(Action<AppSettings> toggleAction)
    {
        toggleAction(_settings);
        _settings.EnsureAtLeastOneMetricVisible();
        _settingsStore.Save(_settings);

        _latestSnapshot = _hardwareService.Sample(_settings);
        _overlay.UpdateData(_latestSnapshot, _settings, _isLightTheme);
        SyncTaskbarPosition(forceRedraw: true);
    }

    private void PopulateMenuState()
    {
        _showRamQuickItem.Checked = _settings.ShowRam;
        _showPowerQuickItem.Checked = _settings.ShowPower;
        _showCpuItem.Checked = _settings.ShowCpu;
        _showGpuItem.Checked = _settings.ShowGpu;
        _showNetItem.Checked = _settings.ShowNetwork;
        _showRamSubItem.Checked = _settings.ShowRam;
        _showPowerSubItem.Checked = _settings.ShowPower;

        int count = _settings.VisibleMetricCount;
        _showCpuItem.Enabled = !(_settings.ShowCpu && count <= 1);
        _showGpuItem.Enabled = !(_settings.ShowGpu && count <= 1);
        _showNetItem.Enabled = !(_settings.ShowNetwork && count <= 1);
        _showRamSubItem.Enabled = !(_settings.ShowRam && count <= 1);
        _showPowerSubItem.Enabled = !(_settings.ShowPower && count <= 1);

        _hideFullscreenItem.Checked = _settings.HideInFullscreen;
        _startWithWindowsItem.Checked = _autoStartService.IsEnabled();
        _installPawnIoItem.Visible = !_latestSnapshot.PawnIoInstalled;

        PopulateTextSizeSubmenu();
        PopulateGpuSubmenu();
        PopulateNetworkSubmenu();
    }

    private void PopulateTextSizeSubmenu()
    {
        _textSizeMenu.DropDownItems.Clear();

        (TextSizePreset Preset, string Label)[] presets =
        [
            (TextSizePreset.Small, "Small"),
            (TextSizePreset.Normal, "Normal (Default)"),
            (TextSizePreset.Large, "Large"),
            (TextSizePreset.ExtraLarge, "Extra Large")
        ];

        foreach ((TextSizePreset preset, string label) in presets)
        {
            var item = new ToolStripMenuItem(label)
            {
                Checked = _settings.TextSize == preset
            };
            item.Click += (_, _) =>
            {
                _settings.TextSize = preset;
                _settingsStore.Save(_settings);
                ApplyImmediateSample();
            };
            _textSizeMenu.DropDownItems.Add(item);
        }
    }

    private void PopulateGpuSubmenu()
    {
        _gpuMenu.DropDownItems.Clear();

        var autoItem = new ToolStripMenuItem("Auto (Prefer Discrete)")
        {
            Checked = string.IsNullOrWhiteSpace(_settings.SelectedGpuId)
        };
        autoItem.Click += (_, _) =>
        {
            _settings.SelectedGpuId = null;
            _settingsStore.Save(_settings);
            ApplyImmediateSample();
        };
        _gpuMenu.DropDownItems.Add(autoItem);

        IReadOnlyList<DeviceOption> gpus = _hardwareService.GetGpuOptions();
        if (gpus.Count > 0)
        {
            _gpuMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (DeviceOption gpu in gpus)
            {
                string suffix = gpu.IsPreferred ? " (Discrete)" : string.Empty;
                var item = new ToolStripMenuItem($"{gpu.DisplayName}{suffix}")
                {
                    Checked = string.Equals(_settings.SelectedGpuId, gpu.Id, StringComparison.Ordinal)
                };
                item.Click += (_, _) =>
                {
                    _settings.SelectedGpuId = gpu.Id;
                    _settingsStore.Save(_settings);
                    ApplyImmediateSample();
                };
                _gpuMenu.DropDownItems.Add(item);
            }
        }
    }

    private void PopulateNetworkSubmenu()
    {
        _networkMenu.DropDownItems.Clear();

        var autoItem = new ToolStripMenuItem("Auto (All Physical)")
        {
            Checked = string.IsNullOrWhiteSpace(_settings.SelectedNetworkAdapterId)
        };
        autoItem.Click += (_, _) =>
        {
            _settings.SelectedNetworkAdapterId = null;
            _settingsStore.Save(_settings);
            ApplyImmediateSample();
        };
        _networkMenu.DropDownItems.Add(autoItem);

        IReadOnlyList<DeviceOption> adapters = _hardwareService.GetNetworkOptions();
        if (adapters.Count > 0)
        {
            _networkMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (DeviceOption adapter in adapters)
            {
                var item = new ToolStripMenuItem(adapter.DisplayName)
                {
                    Checked = string.Equals(_settings.SelectedNetworkAdapterId, adapter.Id, StringComparison.Ordinal)
                };
                item.Click += (_, _) =>
                {
                    _settings.SelectedNetworkAdapterId = adapter.Id;
                    _settingsStore.Save(_settings);
                    ApplyImmediateSample();
                };
                _networkMenu.DropDownItems.Add(item);
            }
        }
    }

    private void ApplyImmediateSample()
    {
        _latestSnapshot = _hardwareService.Sample(_settings);
        _overlay.UpdateData(_latestSnapshot, _settings, _isLightTheme);
        SyncTaskbarPosition(forceRedraw: true);
    }

    private void OnToggleStartWithWindows(object? sender, EventArgs e)
    {
        bool targetState = !_autoStartService.IsEnabled();
        (bool success, string? error) = _autoStartService.SetEnabled(targetState);
        if (!success)
        {
            MessageBox.Show(
                $"Unable to update startup task:\n{error}",
                "TaskbarMonitor",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void OnInstallPawnIoClick(object? sender, EventArgs e)
    {
        DialogResult choice = MessageBox.Show(
            "Reading CPU temperature on Windows 11 requires the PawnIO kernel driver.\n\n" +
            "Click Yes to install PawnIO now via winget (namazso.PawnIO), or No to open the official PawnIO website.",
            "Install PawnIO Driver",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Information);

        if (choice == DialogResult.Yes)
        {
            try
            {
                using Process? proc = Process.Start(new ProcessStartInfo
                {
                    FileName = "winget.exe",
                    Arguments = "install --id namazso.PawnIO --accept-source-agreements --accept-package-agreements",
                    UseShellExecute = true
                });
                proc?.WaitForExit(120_000);
                _hardwareService.RefreshHardware();
                ApplyImmediateSample();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to run winget:\n{ex.Message}\n\nYou can install manually from https://pawnio.eu/",
                    "TaskbarMonitor",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        else if (choice == DialogResult.No)
        {
            LaunchProcess("https://pawnio.eu/");
        }
    }

    private static void LaunchProcess(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore launch failures.
        }
    }

    protected override void ExitThreadCore()
    {
        Cleanup();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cleanup();
        }

        base.Dispose(disposing);
    }

    private void Cleanup()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _cts.Cancel();
        }
        catch
        {
            // Ignore cancellation race.
        }

        _positionTimer.Stop();
        _positionTimer.Dispose();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _trayIconBitmap.Dispose();

        if (!_tooltip.IsDisposed)
        {
            _tooltip.Close();
            _tooltip.Dispose();
        }

        if (!_overlay.IsDisposed)
        {
            _overlay.Close();
            _overlay.Dispose();
        }

        try
        {
            _samplingTask.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // Ignore shutdown timeout.
        }

        _cts.Dispose();
        _hardwareService.Dispose();
    }
}

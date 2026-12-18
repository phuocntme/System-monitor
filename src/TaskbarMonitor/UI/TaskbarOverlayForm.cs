using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using TaskbarMonitor.Core.Formatting;
using TaskbarMonitor.Core.Models;
using TaskbarMonitor.Native;

namespace TaskbarMonitor.UI;

internal sealed class TaskbarOverlayForm : Form
{
    private const int MarginPadPx = 7;
    private const int ColumnGapPx = 12;

    private readonly uint _taskbarCreatedMsg;

    private HardwareSnapshot _snapshot = HardwareSnapshot.Empty;
    private AppSettings _settings = new();
    private bool _isLightTheme;
    private bool _isHovered;
    private uint _dpi = 96;
    private int _targetHeight = 46;
    private TextSizePreset _currentTextPreset = TextSizePreset.Normal;
    private Size _measuredSize = new(240, 46);
    private GdiHintedFont _gdiFont;

    public event EventHandler? ThemeChanged;
    public event EventHandler? TaskbarRecreated;
    public event EventHandler<uint>? DpiUpdated;
    public event EventHandler<bool>? HoverChanged;
    public event EventHandler<Point>? ContextMenuRequested;

    public TaskbarOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Default;

        _taskbarCreatedMsg = Win32Interop.RegisterWindowMessage("TaskbarCreated");
        _gdiFont = CreateHintedFont(_dpi, _currentTextPreset);
        Size = _measuredSize;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= Win32Interop.WS_EX_LAYERED |
                          Win32Interop.WS_EX_TOOLWINDOW |
                          Win32Interop.WS_EX_TOPMOST |
                          Win32Interop.WS_EX_NOACTIVATE;
            cp.ClassStyle |= Win32Interop.CS_DBLCLKS;
            return cp;
        }
    }

    public Size CurrentPixelSize => _measuredSize;

    public void UpdateTheme(bool isLightTheme)
    {
        if (_isLightTheme != isLightTheme)
        {
            _isLightTheme = isLightTheme;
            RenderAndPresent();
        }
    }

    public void UpdateLayoutMetrics(uint dpi, int taskbarHeight)
    {
        dpi = dpi == 0 ? 96 : dpi;
        float scale = dpi / 96f;
        int desiredHeight = Math.Max((int)Math.Round(42 * scale), taskbarHeight - (int)Math.Round(2 * scale));
        desiredHeight = Math.Clamp(desiredHeight, 34, 96);

        bool changed = false;
        if (_dpi != dpi)
        {
            _dpi = dpi;
            ReplaceFont();
            changed = true;
        }

        if (_targetHeight != desiredHeight)
        {
            _targetHeight = desiredHeight;
            changed = true;
        }

        if (changed)
        {
            RecalculateWidth();
            RenderAndPresent();
        }
    }

    public void UpdateData(HardwareSnapshot snapshot, AppSettings settings, bool isLightTheme)
    {
        _snapshot = snapshot;
        _settings = settings;
        _isLightTheme = isLightTheme;

        if (_currentTextPreset != settings.TextSize)
        {
            _currentTextPreset = settings.TextSize;
            ReplaceFont();
        }

        RecalculateWidth();
        RenderAndPresent();
    }

    public void SetPositionOnly(int x, int y)
    {
        if (!IsHandleCreated)
        {
            return;
        }

        if (Left != x || Top != y)
        {
            Win32Interop.SetWindowPos(
                Handle,
                Win32Interop.HWND_TOPMOST,
                x,
                y,
                _measuredSize.Width,
                _measuredSize.Height,
                Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_NOSIZE);
        }
    }

    public void EnsureTopMost()
    {
        if (!IsHandleCreated || !Visible)
        {
            return;
        }

        Win32Interop.SetWindowPos(
            Handle,
            Win32Interop.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RecalculateWidth();
        RenderAndPresent();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (!_isHovered)
        {
            _isHovered = true;
            RenderAndPresent();
            HoverChanged?.Invoke(this, true);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_isHovered)
        {
            _isHovered = false;
            RenderAndPresent();
            HoverChanged?.Invoke(this, false);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            Win32Interop.SetForegroundWindow(Handle);
            ContextMenuRequested?.Invoke(this, Cursor.Position);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left)
        {
            OpenTaskManager();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Interop.WM_MOUSEACTIVATE)
        {
            m.Result = new IntPtr(Win32Interop.MA_NOACTIVATE);
            return;
        }

        if (m.Msg == Win32Interop.WM_SETTINGCHANGE)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (m.Msg == Win32Interop.WM_DPICHANGED)
        {
            uint newDpi = (uint)(m.WParam.ToInt64() & 0xFFFF);
            if (newDpi > 0)
            {
                DpiUpdated?.Invoke(this, newDpi);
            }
        }
        else if (_taskbarCreatedMsg != 0 && (uint)m.Msg == _taskbarCreatedMsg)
        {
            TaskbarRecreated?.Invoke(this, EventArgs.Empty);
        }

        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gdiFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ReplaceFont()
    {
        _gdiFont.Dispose();
        _gdiFont = CreateHintedFont(_dpi, _currentTextPreset);
    }

    private void RecalculateWidth()
    {
        float scale = _dpi / 96f;
        int padX = (int)Math.Round(MarginPadPx * scale);
        int colGap = (int)Math.Round(ColumnGapPx * scale);

        LayoutWidths widths = MeasureColumns(scale);
        int totalWidth = padX * 2;
        int activeCols = 0;

        if (_settings.ShowNetwork)
        {
            totalWidth += widths.NetColWidth;
            activeCols++;
        }

        if (_settings.ShowCpu || _settings.ShowGpu)
        {
            if (activeCols > 0)
            {
                totalWidth += colGap;
            }

            totalWidth += widths.ComputeColWidth;
            activeCols++;
        }

        if (_settings.ShowRam)
        {
            if (activeCols > 0)
            {
                totalWidth += colGap;
            }

            totalWidth += widths.RamColWidth;
            activeCols++;
        }

        if (_settings.ShowPower)
        {
            if (activeCols > 0)
            {
                totalWidth += colGap;
            }

            totalWidth += widths.PowerColWidth;
        }

        totalWidth = Math.Max(totalWidth, (int)Math.Round(70 * scale));
        _measuredSize = new Size(totalWidth, _targetHeight);
    }

    private void RenderAndPresent()
    {
        if (!IsHandleCreated || _measuredSize.Width <= 0 || _measuredSize.Height <= 0)
        {
            return;
        }

        float scale = _dpi / 96f;
        int width = _measuredSize.Width;
        int height = _measuredSize.Height;

        ThemePalette palette = ThemePalette.ForTheme(_isLightTheme);
        LayoutWidths widths = MeasureColumns(scale);
        int padX = (int)Math.Round(MarginPadPx * scale);
        int colGap = (int)Math.Round(ColumnGapPx * scale);

        int capH = _gdiFont.CapHeight;
        int rowGap = Math.Max((int)Math.Round(3 * scale), (height - 2 * capH) / 3);
        int blockH = 2 * capH + rowGap;
        int row1InkTop = Math.Max(1, (height - blockH) / 2);
        int row2InkTop = row1InkTop + capH + rowGap;
        int centerInkTop = Math.Max(1, (height - capH) / 2);

        int row1DrawTop = row1InkTop - _gdiFont.InternalLeading;
        int row2DrawTop = row2InkTop - _gdiFont.InternalLeading;
        int centerDrawTop = centerInkTop - _gdiFont.InternalLeading;
        int cellH = _gdiFont.CellHeight + 2;

        var runs = new List<GdiTextRun>(10);

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // Alpha=1 guarantees mouse hit-testing across the entire transparent widget surface.
            g.Clear(Color.FromArgb(1, 0, 0, 0));

            if (_isHovered)
            {
                using var hoverBrush = new SolidBrush(palette.HoverFill);
                using var hoverBorder = new Pen(palette.HoverBorder, Math.Max(1f, scale));
                using GraphicsPath pill = CreateRoundedRect(
                    new RectangleF(0.5f, 0.5f, width - 1f, height - 1f),
                    4f * scale);
                g.FillPath(hoverBrush, pill);
                g.DrawPath(hoverBorder, pill);
            }

            int x = padX;

            if (_settings.ShowNetwork)
            {
                DrawVectorArrow(g, x, row1InkTop, widths.ArrowWidth, capH, isUp: true, palette.UploadArrow, scale);
                DrawVectorArrow(g, x, row2InkTop, widths.ArrowWidth, capH, isUp: false, palette.DownloadArrow, scale);

                int speedLeft = x + widths.ArrowWidth + widths.InnerGap;
                int speedWidth = widths.NetColWidth - (widths.ArrowWidth + widths.InnerGap);

                runs.Add(new GdiTextRun(
                    MetricFormatter.FormatSpeed(_snapshot.UploadBytesPerSec),
                    new Rectangle(speedLeft, row1DrawTop, speedWidth, cellH),
                    palette.PrimaryText,
                    Win32Interop.DT_RIGHT));

                runs.Add(new GdiTextRun(
                    MetricFormatter.FormatSpeed(_snapshot.DownloadBytesPerSec),
                    new Rectangle(speedLeft, row2DrawTop, speedWidth, cellH),
                    palette.PrimaryText,
                    Win32Interop.DT_RIGHT));

                x += widths.NetColWidth + colGap;
            }

            if (_settings.ShowCpu || _settings.ShowGpu)
            {
                if (_settings.ShowCpu && _settings.ShowGpu)
                {
                    AddComputeRowRuns(runs, x, row1DrawTop, cellH, widths, "CPU", _snapshot.CpuUsagePercent, _snapshot.CpuTempC, palette);
                    AddComputeRowRuns(runs, x, row2DrawTop, cellH, widths, "GPU", _snapshot.GpuUsagePercent, _snapshot.GpuTempC, palette);
                }
                else if (_settings.ShowCpu)
                {
                    AddComputeRowRuns(runs, x, centerDrawTop, cellH, widths, "CPU", _snapshot.CpuUsagePercent, _snapshot.CpuTempC, palette);
                }
                else
                {
                    AddComputeRowRuns(runs, x, centerDrawTop, cellH, widths, "GPU", _snapshot.GpuUsagePercent, _snapshot.GpuTempC, palette);
                }

                x += widths.ComputeColWidth + colGap;
            }

            if (_settings.ShowRam)
            {
                runs.Add(new GdiTextRun(
                    "RAM",
                    new Rectangle(x, row1DrawTop, widths.RamColWidth, cellH),
                    palette.LabelText,
                    Win32Interop.DT_CENTER));

                runs.Add(new GdiTextRun(
                    MetricFormatter.FormatPercent(_snapshot.RamUsagePercent),
                    new Rectangle(x, row2DrawTop, widths.RamColWidth, cellH),
                    palette.ResolveColor(ThresholdEvaluator.EvaluateLoad(_snapshot.RamUsagePercent)),
                    Win32Interop.DT_CENTER));

                x += widths.RamColWidth + colGap;
            }

            if (_settings.ShowPower)
            {
                runs.Add(new GdiTextRun(
                    "PWR",
                    new Rectangle(x, row1DrawTop, widths.PowerColWidth, cellH),
                    palette.LabelText,
                    Win32Interop.DT_CENTER));

                runs.Add(new GdiTextRun(
                    MetricFormatter.FormatWattsShort(_snapshot.SystemPower?.TotalWatts),
                    new Rectangle(x, row2DrawTop, widths.PowerColWidth, cellH),
                    palette.PrimaryText,
                    Win32Interop.DT_CENTER));
            }
        }

        GdiTextRenderer.DrawRuns(bitmap, _gdiFont, runs, _isLightTheme);
        PresentLayeredBitmap(bitmap);
    }

    private static void AddComputeRowRuns(
        List<GdiTextRun> runs,
        int x,
        int drawTop,
        int cellH,
        LayoutWidths widths,
        string label,
        double? loadPct,
        double? tempC,
        ThemePalette palette)
    {
        runs.Add(new GdiTextRun(
            label,
            new Rectangle(x, drawTop, widths.ComputeLabelWidth, cellH),
            palette.LabelText,
            Win32Interop.DT_LEFT));

        int pctLeft = x + widths.ComputeLabelWidth + widths.InnerGap;
        runs.Add(new GdiTextRun(
            MetricFormatter.FormatPercent(loadPct),
            new Rectangle(pctLeft, drawTop, widths.ComputePctWidth, cellH),
            palette.ResolveColor(ThresholdEvaluator.EvaluateLoad(loadPct)),
            Win32Interop.DT_RIGHT));

        int tempLeft = pctLeft + widths.ComputePctWidth + widths.InnerGap;
        runs.Add(new GdiTextRun(
            MetricFormatter.FormatTemp(tempC),
            new Rectangle(tempLeft, drawTop, widths.ComputeTempWidth, cellH),
            palette.ResolveColor(ThresholdEvaluator.EvaluateTemperature(tempC)),
            Win32Interop.DT_RIGHT));
    }

    private static void DrawVectorArrow(
        Graphics g,
        int x,
        int y,
        int width,
        int height,
        bool isUp,
        Color color,
        float scale)
    {
        float stroke = Math.Max(1.75f, 1.85f * scale);
        float cx = x + width / 2f;
        float top = y + 0.8f * scale;
        float bottom = y + height - 0.8f * scale;
        float wing = Math.Max(2.5f, width * 0.44f);

        using var pen = new Pen(color, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        g.DrawLine(pen, cx, top, cx, bottom);
        if (isUp)
        {
            PointF[] head =
            [
                new(cx - wing, top + wing),
                new(cx, top),
                new(cx + wing, top + wing)
            ];
            g.DrawLines(pen, head);
        }
        else
        {
            PointF[] head =
            [
                new(cx - wing, bottom - wing),
                new(cx, bottom),
                new(cx + wing, bottom - wing)
            ];
            g.DrawLines(pen, head);
        }
    }

    private LayoutWidths MeasureColumns(float scale)
    {
        int innerGap = Math.Max(4, (int)Math.Round(5 * scale));
        int arrowWidth = Math.Max(7, (int)Math.Round(_gdiFont.CapHeight * 0.72f));
        int speedWidth = Math.Max(
            _gdiFont.MeasureWidth("999.9 KB/s"),
            _gdiFont.MeasureWidth("99.99 MB/s")) + (int)Math.Round(2 * scale);
        int netWidth = arrowWidth + innerGap + speedWidth;

        int cpuLbl = Math.Max(_gdiFont.MeasureWidth("CPU"), _gdiFont.MeasureWidth("GPU"));
        int pctWidth = _gdiFont.MeasureWidth("100%") + (int)Math.Round(2 * scale);
        int tempWidth = Math.Max(_gdiFont.MeasureWidth("100°C"), _gdiFont.MeasureWidth("--°C")) + (int)Math.Round(2 * scale);
        int computeWidth = cpuLbl + innerGap + pctWidth + innerGap + tempWidth;

        int ramLbl = _gdiFont.MeasureWidth("RAM");
        int ramWidth = Math.Max(ramLbl, pctWidth) + (int)Math.Round(2 * scale);

        int pwrLbl = _gdiFont.MeasureWidth("PWR");
        int pwrVal = _gdiFont.MeasureWidth("999W");
        int powerWidth = Math.Max(pwrLbl, pwrVal) + (int)Math.Round(2 * scale);

        return new LayoutWidths(
            arrowWidth,
            innerGap,
            netWidth,
            cpuLbl,
            pctWidth,
            tempWidth,
            computeWidth,
            ramWidth,
            powerWidth);
    }

    private void PresentLayeredBitmap(Bitmap bitmap)
    {
        IntPtr screenDc = Win32Interop.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return;
        }

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            memDc = Win32Interop.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                return;
            }

            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = Win32Interop.SelectObject(memDc, hBitmap);

            var topLeft = new Win32Interop.POINT(Left, Top);
            var size = new Win32Interop.SIZE(bitmap.Width, bitmap.Height);
            var sourcePoint = new Win32Interop.POINT(0, 0);
            var blend = new Win32Interop.BLENDFUNCTION
            {
                BlendOp = Win32Interop.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Win32Interop.AC_SRC_ALPHA
            };

            Win32Interop.UpdateLayeredWindow(
                Handle,
                screenDc,
                ref topLeft,
                ref size,
                memDc,
                ref sourcePoint,
                0,
                ref blend,
                Win32Interop.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Interop.SelectObject(memDc, oldBitmap);
            }

            if (hBitmap != IntPtr.Zero)
            {
                Win32Interop.DeleteObject(hBitmap);
            }

            if (memDc != IntPtr.Zero)
            {
                Win32Interop.DeleteDC(memDc);
            }

            Win32Interop.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static GdiHintedFont CreateHintedFont(uint dpi, TextSizePreset preset)
    {
        float scale = (dpi == 0 ? 96 : dpi) / 96f;
        float basePx = preset switch
        {
            TextSizePreset.Small => 12.5f,
            TextSizePreset.Normal => 14.0f,
            TextSizePreset.Large => 15.5f,
            TextSizePreset.ExtraLarge => 17.0f,
            _ => 14.0f
        };

        int emPx = (int)Math.Round(basePx * scale);
        return new GdiHintedFont(emPx, Win32Interop.FW_SEMIBOLD);
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void OpenTaskManager()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "taskmgr.exe",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore launch failures.
        }
    }

    private readonly record struct LayoutWidths(
        int ArrowWidth,
        int InnerGap,
        int NetColWidth,
        int ComputeLabelWidth,
        int ComputePctWidth,
        int ComputeTempWidth,
        int ComputeColWidth,
        int RamColWidth,
        int PowerColWidth);

    private readonly record struct ThemePalette(
        Color PrimaryText,
        Color LabelText,
        Color Warning,
        Color Critical,
        Color UploadArrow,
        Color DownloadArrow,
        Color HoverFill,
        Color HoverBorder)
    {
        public Color ResolveColor(SeverityLevel level) => level switch
        {
            SeverityLevel.Critical => Critical,
            SeverityLevel.Warning => Warning,
            _ => PrimaryText
        };

        public static ThemePalette ForTheme(bool isLight) => isLight
            ? new ThemePalette(
                PrimaryText: Color.FromArgb(255, 16, 16, 16),
                LabelText: Color.FromArgb(255, 52, 60, 68),
                Warning: Color.FromArgb(255, 184, 93, 0),
                Critical: Color.FromArgb(255, 196, 43, 28),
                UploadArrow: Color.FromArgb(255, 0, 95, 184),
                DownloadArrow: Color.FromArgb(255, 15, 123, 15),
                HoverFill: Color.FromArgb(22, 0, 0, 0),
                HoverBorder: Color.FromArgb(34, 0, 0, 0))
            : new ThemePalette(
                PrimaryText: Color.FromArgb(255, 255, 255, 255),
                LabelText: Color.FromArgb(255, 224, 232, 240),
                Warning: Color.FromArgb(255, 255, 200, 61),
                Critical: Color.FromArgb(255, 255, 92, 92),
                UploadArrow: Color.FromArgb(255, 76, 194, 255),
                DownloadArrow: Color.FromArgb(255, 92, 230, 105),
                HoverFill: Color.FromArgb(26, 255, 255, 255),
                HoverBorder: Color.FromArgb(38, 255, 255, 255));
    }
}

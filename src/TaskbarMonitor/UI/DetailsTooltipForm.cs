using System.Drawing.Drawing2D;
using System.Drawing.Text;
using TaskbarMonitor.Core.Formatting;
using TaskbarMonitor.Core.Logic;
using TaskbarMonitor.Core.Models;
using TaskbarMonitor.Native;

namespace TaskbarMonitor.UI;

internal sealed class DetailsTooltipForm : Form
{
    private IReadOnlyList<TooltipSection> _sections = [];
    private bool _isLightTheme;
    private uint _dpi = 96;
    private Font _titleFont;
    private Font _subtitleFont;
    private Font _bodyFont;

    public DetailsTooltipForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;

        (_titleFont, _subtitleFont, _bodyFont) = CreateFonts(_dpi);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= Win32Interop.WS_EX_TOOLWINDOW |
                          Win32Interop.WS_EX_TOPMOST |
                          Win32Interop.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int roundPref = Win32Interop.DWMWCP_ROUND;
            _ = Win32Interop.DwmSetWindowAttribute(
                Handle,
                Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref roundPref,
                sizeof(int));
        }
        catch
        {
            // Ignore on systems without DWM corner support.
        }
    }

    public void UpdateContent(HardwareSnapshot snapshot, bool isLightTheme, uint dpi)
    {
        dpi = dpi == 0 ? 96 : dpi;
        if (_dpi != dpi)
        {
            _dpi = dpi;
            _titleFont.Dispose();
            _subtitleFont.Dispose();
            _bodyFont.Dispose();
            (_titleFont, _subtitleFont, _bodyFont) = CreateFonts(dpi);
        }

        _isLightTheme = isLightTheme;
        _sections = MetricFormatter.BuildTooltipSections(snapshot);

        float scale = _dpi / 96f;
        int padX = (int)Math.Round(12 * scale);
        int padY = (int)Math.Round(10 * scale);
        int lineGap = (int)Math.Round(2 * scale);
        int sectionGap = (int)Math.Round(7 * scale);
        int dividerBlock = (int)Math.Round(9 * scale);
        int titleGap = (int)Math.Round(12 * scale);
        int minWidth = (int)Math.Round(300 * scale);
        int maxWidth = (int)Math.Round(430 * scale);

        int requiredWidth = minWidth;
        int totalHeight = padY * 2;

        using (Graphics g = CreateGraphics())
        {
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using var measureFormat = new StringFormat(StringFormatFlags.NoWrap);

            for (int i = 0; i < _sections.Count; i++)
            {
                TooltipSection section = _sections[i];
                SizeF titleSize = g.MeasureString(section.Title, _titleFont, maxWidth, measureFormat);
                float headerWidth = titleSize.Width;

                if (!string.IsNullOrWhiteSpace(section.Subtitle))
                {
                    SizeF subSize = g.MeasureString(section.Subtitle, _subtitleFont, maxWidth, measureFormat);
                    headerWidth += titleGap + subSize.Width;
                }

                requiredWidth = Math.Max(requiredWidth, (int)Math.Ceiling(headerWidth) + padX * 2);
                totalHeight += (int)Math.Ceiling(titleSize.Height);

                foreach (TooltipLine line in section.Lines)
                {
                    SizeF lineSize = g.MeasureString(line.Text, _bodyFont, maxWidth, measureFormat);
                    requiredWidth = Math.Max(requiredWidth, (int)Math.Ceiling(lineSize.Width) + padX * 2);
                    totalHeight += lineGap + (int)Math.Ceiling(lineSize.Height);
                }

                if (i < _sections.Count - 1)
                {
                    totalHeight += sectionGap + dividerBlock;
                }
            }
        }

        Size = new Size(Math.Clamp(requiredWidth, minWidth, maxWidth), totalHeight);
        Invalidate();
    }

    public void ShowAnchoredAbove(IntRect anchorRect, IntRect monitorRect)
    {
        float scale = _dpi / 96f;
        int gap = (int)Math.Round(8 * scale);
        int margin = (int)Math.Round(8 * scale);

        int x = anchorRect.Left + (anchorRect.Width - Width) / 2;
        int minX = monitorRect.Left + margin;
        int maxX = monitorRect.Right - Width - margin;
        if (maxX >= minX)
        {
            x = Math.Clamp(x, minX, maxX);
        }

        int y = anchorRect.Top - Height - gap;
        if (y < monitorRect.Top + margin)
        {
            y = anchorRect.Bottom + gap;
        }

        Location = new Point(x, y);
        if (!Visible)
        {
            Show();
        }

        Win32Interop.SetWindowPos(
            Handle,
            Win32Interop.HWND_TOPMOST,
            x,
            y,
            Width,
            Height,
            Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Interop.WM_MOUSEACTIVATE)
        {
            m.Result = new IntPtr(Win32Interop.MA_NOACTIVATE);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        Color bg = _isLightTheme ? Color.FromArgb(255, 249, 249, 249) : Color.FromArgb(255, 36, 36, 38);
        Color border = _isLightTheme ? Color.FromArgb(255, 206, 206, 206) : Color.FromArgb(255, 76, 76, 80);
        Color dividerColor = _isLightTheme ? Color.FromArgb(255, 228, 228, 228) : Color.FromArgb(255, 58, 58, 62);
        Color titleColor = _isLightTheme ? Color.FromArgb(255, 16, 16, 16) : Color.FromArgb(255, 255, 255, 255);
        Color primaryColor = _isLightTheme ? Color.FromArgb(255, 36, 36, 36) : Color.FromArgb(255, 232, 234, 238);
        Color mutedColor = _isLightTheme ? Color.FromArgb(255, 96, 96, 96) : Color.FromArgb(255, 168, 174, 184);
        Color warningColor = _isLightTheme ? Color.FromArgb(255, 184, 93, 0) : Color.FromArgb(255, 255, 200, 61);
        Color criticalColor = _isLightTheme ? Color.FromArgb(255, 196, 43, 28) : Color.FromArgb(255, 255, 92, 92);

        g.Clear(bg);
        using var borderPen = new Pen(border, 1f);
        g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

        float scale = _dpi / 96f;
        float padX = 12f * scale;
        float padY = 10f * scale;
        float lineGap = 2f * scale;
        float sectionGap = 7f * scale;
        float dividerBlock = 9f * scale;
        float contentWidth = Math.Max(40f, Width - padX * 2f);

        using var dividerPen = new Pen(dividerColor, 1f);
        using var titleBrush = new SolidBrush(titleColor);
        using var primaryBrush = new SolidBrush(primaryColor);
        using var mutedBrush = new SolidBrush(mutedColor);
        using var warningBrush = new SolidBrush(warningColor);
        using var criticalBrush = new SolidBrush(criticalColor);

        using var leftFormat = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Near,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var rightEllipsisFormat = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Far,
            Trimming = StringTrimming.EllipsisCharacter
        };

        float y = padY;
        for (int i = 0; i < _sections.Count; i++)
        {
            TooltipSection section = _sections[i];
            SizeF titleSize = g.MeasureString(section.Title, _titleFont, (int)contentWidth, leftFormat);
            g.DrawString(section.Title, _titleFont, titleBrush, padX, y, leftFormat);

            if (!string.IsNullOrWhiteSpace(section.Subtitle))
            {
                float subLeft = padX + titleSize.Width + 10f * scale;
                float subWidth = Math.Max(20f, (padX + contentWidth) - subLeft);
                var subRect = new RectangleF(subLeft, y + 1f * scale, subWidth, titleSize.Height);
                g.DrawString(section.Subtitle, _subtitleFont, mutedBrush, subRect, rightEllipsisFormat);
            }

            y += titleSize.Height;

            foreach (TooltipLine line in section.Lines)
            {
                y += lineGap;
                Brush brush = line.Severity switch
                {
                    SeverityLevel.Critical => criticalBrush,
                    SeverityLevel.Warning => warningBrush,
                    _ => line.IsMuted ? mutedBrush : primaryBrush
                };

                var lineRect = new RectangleF(padX, y, contentWidth, _bodyFont.Height + 4f);
                g.DrawString(line.Text, _bodyFont, brush, lineRect, leftFormat);
                y += g.MeasureString(line.Text, _bodyFont, (int)contentWidth, leftFormat).Height;
            }

            if (i < _sections.Count - 1)
            {
                y += sectionGap;
                float lineY = y + dividerBlock * 0.45f;
                g.DrawLine(dividerPen, padX, lineY, Width - padX, lineY);
                y += dividerBlock;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _subtitleFont.Dispose();
            _bodyFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private static (Font Title, Font Subtitle, Font Body) CreateFonts(uint dpi)
    {
        float scale = dpi / 96f;
        float titlePx = 12.5f * scale;
        float subPx = 11.5f * scale;
        float bodyPx = 12f * scale;

        return (
            new Font("Segoe UI", titlePx, FontStyle.Bold, GraphicsUnit.Pixel),
            new Font("Segoe UI", subPx, FontStyle.Regular, GraphicsUnit.Pixel),
            new Font("Segoe UI Semibold", bodyPx, FontStyle.Regular, GraphicsUnit.Pixel));
    }
}

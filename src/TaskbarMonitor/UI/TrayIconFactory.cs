using System.Drawing.Drawing2D;
using TaskbarMonitor.Native;

namespace TaskbarMonitor.UI;

internal static class TrayIconFactory
{
    public static Icon CreateMonitorIcon()
    {
        using var bitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(255, 28, 34, 44));
            using var borderPen = new Pen(Color.FromArgb(255, 96, 205, 255), 2.0f);
            using GraphicsPath path = CreateRoundedRect(new RectangleF(2, 2, 28, 28), 6);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            // Pulse / telemetry waveform glyph
            using var pulsePen = new Pen(Color.FromArgb(255, 108, 203, 95), 2.4f)
            {
                LineJoin = LineJoin.Round,
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            PointF[] points =
            [
                new(6, 18),
                new(10.5f, 18),
                new(13.5f, 10),
                new(17.5f, 22),
                new(21, 14),
                new(26, 14)
            ];
            g.DrawLines(pulsePen, points);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Win32Interop.DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

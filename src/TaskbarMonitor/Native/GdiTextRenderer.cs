using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TaskbarMonitor.Native;

/// <summary>
/// Wraps a TrueType-hinted Win32 GDI HFONT with cached typographic metrics.
/// </summary>
internal sealed class GdiHintedFont : IDisposable
{
    public IntPtr Handle { get; private set; }
    public int EmHeightPx { get; }
    public int CellHeight { get; }
    public int Ascent { get; }
    public int InternalLeading { get; }
    public int CapHeight => Math.Max(1, Ascent - InternalLeading);

    public GdiHintedFont(int emHeightPx, int weight = Win32Interop.FW_SEMIBOLD)
    {
        EmHeightPx = Math.Max(8, emHeightPx);
        Handle = Win32Interop.CreateFontW(
            cHeight: -EmHeightPx,
            cWidth: 0,
            cEscapement: 0,
            cOrientation: 0,
            cWeight: weight,
            bItalic: 0,
            bUnderline: 0,
            bStrikeOut: 0,
            iCharSet: Win32Interop.DEFAULT_CHARSET,
            iOutPrecision: Win32Interop.OUT_TT_PRECIS,
            iClipPrecision: Win32Interop.CLIP_DEFAULT_PRECIS,
            iQuality: Win32Interop.ANTIALIASED_QUALITY,
            iPitchAndFamily: Win32Interop.FF_SWISS,
            pszFaceName: "Segoe UI Semibold");

        if (Handle == IntPtr.Zero)
        {
            Handle = Win32Interop.CreateFontW(
                -EmHeightPx, 0, 0, 0, weight, 0, 0, 0,
                Win32Interop.DEFAULT_CHARSET,
                Win32Interop.OUT_TT_PRECIS,
                Win32Interop.CLIP_DEFAULT_PRECIS,
                Win32Interop.ANTIALIASED_QUALITY,
                Win32Interop.FF_SWISS,
                "Segoe UI");
        }

        IntPtr screenDc = Win32Interop.GetDC(IntPtr.Zero);
        IntPtr memDc = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;
        try
        {
            memDc = Win32Interop.CreateCompatibleDC(screenDc);
            oldFont = Win32Interop.SelectObject(memDc, Handle);
            if (Win32Interop.GetTextMetricsW(memDc, out Win32Interop.TEXTMETRICW tm))
            {
                CellHeight = tm.tmHeight;
                Ascent = tm.tmAscent;
                InternalLeading = tm.tmInternalLeading;
            }
            else
            {
                CellHeight = (int)Math.Round(EmHeightPx * 1.33);
                Ascent = (int)Math.Round(EmHeightPx * 1.08);
                InternalLeading = Math.Max(1, Ascent - (int)Math.Round(EmHeightPx * 0.75));
            }
        }
        finally
        {
            if (oldFont != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Interop.SelectObject(memDc, oldFont);
            }

            if (memDc != IntPtr.Zero)
            {
                Win32Interop.DeleteDC(memDc);
            }

            if (screenDc != IntPtr.Zero)
            {
                Win32Interop.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    public int MeasureWidth(string text)
    {
        if (string.IsNullOrEmpty(text) || Handle == IntPtr.Zero)
        {
            return 0;
        }

        IntPtr screenDc = Win32Interop.GetDC(IntPtr.Zero);
        IntPtr memDc = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;
        try
        {
            memDc = Win32Interop.CreateCompatibleDC(screenDc);
            oldFont = Win32Interop.SelectObject(memDc, Handle);
            var rc = new Win32Interop.RECT();
            Win32Interop.DrawTextW(
                memDc,
                text,
                text.Length,
                ref rc,
                Win32Interop.DT_CALCRECT | Win32Interop.DT_SINGLELINE | Win32Interop.DT_NOPREFIX);
            return Math.Max(0, rc.Right - rc.Left);
        }
        finally
        {
            if (oldFont != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Interop.SelectObject(memDc, oldFont);
            }

            if (memDc != IntPtr.Zero)
            {
                Win32Interop.DeleteDC(memDc);
            }

            if (screenDc != IntPtr.Zero)
            {
                Win32Interop.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            Win32Interop.DeleteObject(Handle);
            Handle = IntPtr.Zero;
        }
    }
}

internal readonly record struct GdiTextRun(
    string Text,
    Rectangle Bounds,
    Color Color,
    uint AlignFlags);

/// <summary>
/// Rasterizes TrueType-hinted GDI text onto a 32-bit premultiplied ARGB layered bitmap
/// with sRGB gamma compensation so glyphs match native Windows 11 DirectWrite sharpness.
/// </summary>
internal static class GdiTextRenderer
{
    private static readonly byte[] DarkThemeAlphaLut = BuildGammaLut(0.64);
    private static readonly byte[] LightThemeAlphaLut = BuildGammaLut(0.84);

    public static void DrawRuns(
        Bitmap targetPArgb,
        GdiHintedFont font,
        IReadOnlyList<GdiTextRun> runs,
        bool isLightTheme)
    {
        if (runs.Count == 0 || font.Handle == IntPtr.Zero)
        {
            return;
        }

        int width = targetPArgb.Width;
        int height = targetPArgb.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        byte[] gammaLut = isLightTheme ? LightThemeAlphaLut : DarkThemeAlphaLut;

        IntPtr screenDc = Win32Interop.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return;
        }

        IntPtr memDc = IntPtr.Zero;
        IntPtr hDib = IntPtr.Zero;
        IntPtr oldDib = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;

        try
        {
            memDc = Win32Interop.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                return;
            }

            var bmi = new Win32Interop.BITMAPINFO
            {
                bmiHeader = new Win32Interop.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32Interop.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = Win32Interop.BI_RGB
                }
            };

            hDib = Win32Interop.CreateDIBSection(memDc, ref bmi, Win32Interop.DIB_RGB_COLORS, out IntPtr ppvBits, IntPtr.Zero, 0);
            if (hDib == IntPtr.Zero || ppvBits == IntPtr.Zero)
            {
                return;
            }

            oldDib = Win32Interop.SelectObject(memDc, hDib);
            oldFont = Win32Interop.SelectObject(memDc, font.Handle);
            Win32Interop.SetBkMode(memDc, Win32Interop.TRANSPARENT);
            Win32Interop.SetTextColor(memDc, 0x00FFFFFF);

            BitmapData bmpData = targetPArgb.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadWrite,
                PixelFormat.Format32bppPArgb);

            try
            {
                int dstStride = bmpData.Stride;
                byte[] dstBytes = new byte[dstStride * height];
                Marshal.Copy(bmpData.Scan0, dstBytes, 0, dstBytes.Length);

                int srcStride = width * 4;
                byte[] scratchRow = new byte[srcStride];

                foreach (GdiTextRun run in runs)
                {
                    if (string.IsNullOrEmpty(run.Text))
                    {
                        continue;
                    }

                    int x0 = Math.Clamp(run.Bounds.Left - 2, 0, width);
                    int y0 = Math.Clamp(run.Bounds.Top - 2, 0, height);
                    int x1 = Math.Clamp(run.Bounds.Right + 2, 0, width);
                    int y1 = Math.Clamp(run.Bounds.Bottom + 2, 0, height);
                    if (x1 <= x0 || y1 <= y0)
                    {
                        continue;
                    }

                    Win32Interop.PatBlt(memDc, x0, y0, x1 - x0, y1 - y0, Win32Interop.BLACKNESS);

                    var rc = new Win32Interop.RECT
                    {
                        Left = run.Bounds.Left,
                        Top = run.Bounds.Top,
                        Right = run.Bounds.Right,
                        Bottom = run.Bounds.Bottom
                    };

                    Win32Interop.DrawTextW(
                        memDc,
                        run.Text,
                        run.Text.Length,
                        ref rc,
                        run.AlignFlags | Win32Interop.DT_SINGLELINE | Win32Interop.DT_NOPREFIX | Win32Interop.DT_NOCLIP);

                    Win32Interop.GdiFlush();

                    int cr = run.Color.R;
                    int cg = run.Color.G;
                    int cb = run.Color.B;

                    for (int y = y0; y < y1; y++)
                    {
                        IntPtr srcRowPtr = IntPtr.Add(ppvBits, y * srcStride);
                        Marshal.Copy(srcRowPtr, scratchRow, 0, srcStride);
                        int dstRowOffset = y * dstStride;

                        for (int x = x0; x < x1; x++)
                        {
                            byte coverage = scratchRow[x * 4 + 1];
                            if (coverage == 0)
                            {
                                continue;
                            }

                            int a = gammaLut[coverage];
                            if (a == 0)
                            {
                                continue;
                            }

                            int sr = (cr * a + 127) / 255;
                            int sg = (cg * a + 127) / 255;
                            int sb = (cb * a + 127) / 255;

                            int dIdx = dstRowOffset + x * 4;
                            int invA = 255 - a;

                            dstBytes[dIdx + 0] = (byte)Math.Min(255, sb + (dstBytes[dIdx + 0] * invA + 127) / 255);
                            dstBytes[dIdx + 1] = (byte)Math.Min(255, sg + (dstBytes[dIdx + 1] * invA + 127) / 255);
                            dstBytes[dIdx + 2] = (byte)Math.Min(255, sr + (dstBytes[dIdx + 2] * invA + 127) / 255);
                            dstBytes[dIdx + 3] = (byte)Math.Min(255, a + (dstBytes[dIdx + 3] * invA + 127) / 255);
                        }
                    }
                }

                Marshal.Copy(dstBytes, 0, bmpData.Scan0, dstBytes.Length);
            }
            finally
            {
                targetPArgb.UnlockBits(bmpData);
            }
        }
        finally
        {
            if (oldFont != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Interop.SelectObject(memDc, oldFont);
            }

            if (oldDib != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                Win32Interop.SelectObject(memDc, oldDib);
            }

            if (hDib != IntPtr.Zero)
            {
                Win32Interop.DeleteObject(hDib);
            }

            if (memDc != IntPtr.Zero)
            {
                Win32Interop.DeleteDC(memDc);
            }

            Win32Interop.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static byte[] BuildGammaLut(double gamma)
    {
        var lut = new byte[256];
        lut[0] = 0;
        lut[255] = 255;
        for (int i = 1; i < 255; i++)
        {
            double normalized = i / 255.0;
            int boosted = (int)Math.Round(Math.Pow(normalized, gamma) * 255.0);
            lut[i] = (byte)Math.Clamp(boosted, 0, 255);
        }

        return lut;
    }
}

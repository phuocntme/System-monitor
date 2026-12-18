namespace TaskbarMonitor.Core.Logic;

public readonly record struct IntRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public static IntRect FromXywh(int x, int y, int width, int height) =>
        new(x, y, x + width, y + height);
}

public static class DockLayoutCalculator
{
    public static IntRect CalculateDockBounds(
        IntRect taskbarRect,
        IntRect trayRect,
        int widgetWidth,
        int widgetHeight,
        int marginPx,
        int horizontalOffsetPx)
    {
        int x = trayRect.Left - widgetWidth - marginPx - horizontalOffsetPx;
        int minX = taskbarRect.Left + marginPx;
        int maxX = taskbarRect.Right - widgetWidth;

        if (maxX >= minX)
        {
            x = Math.Clamp(x, minX, maxX);
        }
        else
        {
            x = taskbarRect.Left;
        }

        int y = taskbarRect.Top + (taskbarRect.Height - widgetHeight) / 2;
        return IntRect.FromXywh(x, y, widgetWidth, widgetHeight);
    }

    public static bool IsTaskbarHidden(IntRect taskbarRect, IntRect monitorRect)
    {
        if (taskbarRect.Width <= 0 || taskbarRect.Height <= 0)
        {
            return true;
        }

        int overlapX = Math.Max(0, Math.Min(taskbarRect.Right, monitorRect.Right) - Math.Max(taskbarRect.Left, monitorRect.Left));
        int overlapY = Math.Max(0, Math.Min(taskbarRect.Bottom, monitorRect.Bottom) - Math.Max(taskbarRect.Top, monitorRect.Top));

        return overlapX < 12 || overlapY < 12;
    }

    public static bool IsWindowCoveringMonitor(IntRect windowRect, IntRect monitorRect, int tolerancePx = 2)
    {
        if (windowRect.Width <= 0 || windowRect.Height <= 0 || monitorRect.Width <= 0 || monitorRect.Height <= 0)
        {
            return false;
        }

        return windowRect.Left <= monitorRect.Left + tolerancePx &&
               windowRect.Top <= monitorRect.Top + tolerancePx &&
               windowRect.Right >= monitorRect.Right - tolerancePx &&
               windowRect.Bottom >= monitorRect.Bottom - tolerancePx;
    }
}

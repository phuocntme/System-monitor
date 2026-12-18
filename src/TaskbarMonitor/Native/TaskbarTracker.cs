using System.Runtime.InteropServices;
using System.Text;
using TaskbarMonitor.Core.Logic;

namespace TaskbarMonitor.Native;

internal readonly record struct TaskbarState(
    bool IsValid,
    bool ShouldShow,
    IntPtr TaskbarHwnd,
    IntRect TaskbarRect,
    IntRect TrayRect,
    IntRect MonitorRect,
    uint Dpi);

internal sealed class TaskbarTracker
{
    public TaskbarState Probe(
        bool hideInFullscreen,
        IntPtr overlayHwnd,
        IntPtr tooltipHwnd)
    {
        IntPtr taskbarHwnd = Win32Interop.FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !Win32Interop.IsWindowVisible(taskbarHwnd))
        {
            return new TaskbarState(false, false, IntPtr.Zero, default, default, default, 96);
        }

        if (!Win32Interop.GetWindowRect(taskbarHwnd, out Win32Interop.RECT taskbarRaw))
        {
            return new TaskbarState(false, false, taskbarHwnd, default, default, default, 96);
        }

        IntPtr trayHwnd = Win32Interop.FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        if (trayHwnd == IntPtr.Zero || !Win32Interop.GetWindowRect(trayHwnd, out Win32Interop.RECT trayRaw))
        {
            return new TaskbarState(false, false, taskbarHwnd, default, default, default, 96);
        }

        IntPtr hMonitor = Win32Interop.MonitorFromWindow(taskbarHwnd, Win32Interop.MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new Win32Interop.MONITORINFO
        {
            cbSize = Marshal.SizeOf<Win32Interop.MONITORINFO>()
        };
        if (hMonitor == IntPtr.Zero || !Win32Interop.GetMonitorInfo(hMonitor, ref monitorInfo))
        {
            return new TaskbarState(false, false, taskbarHwnd, default, default, default, 96);
        }

        IntRect taskbarRect = taskbarRaw.ToIntRect();
        IntRect trayRect = trayRaw.ToIntRect();
        IntRect monitorRect = monitorInfo.rcMonitor.ToIntRect();
        uint dpi = Win32Interop.GetDpiForWindow(taskbarHwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        if (DockLayoutCalculator.IsTaskbarHidden(taskbarRect, monitorRect))
        {
            return new TaskbarState(true, false, taskbarHwnd, taskbarRect, trayRect, monitorRect, dpi);
        }

        if (hideInFullscreen && IsFullscreenActive(taskbarHwnd, hMonitor, monitorRect, overlayHwnd, tooltipHwnd))
        {
            return new TaskbarState(true, false, taskbarHwnd, taskbarRect, trayRect, monitorRect, dpi);
        }

        return new TaskbarState(true, true, taskbarHwnd, taskbarRect, trayRect, monitorRect, dpi);
    }

    public bool IsOverlayBehindTaskbar(IntPtr overlayHwnd, IntPtr taskbarHwnd)
    {
        if (overlayHwnd == IntPtr.Zero || taskbarHwnd == IntPtr.Zero)
        {
            return false;
        }

        IntPtr current = overlayHwnd;
        for (int i = 0; i < 256; i++)
        {
            current = Win32Interop.GetWindow(current, Win32Interop.GW_HWNDPREV);
            if (current == IntPtr.Zero)
            {
                return false;
            }

            if (current == taskbarHwnd)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFullscreenActive(
        IntPtr taskbarHwnd,
        IntPtr taskbarMonitor,
        IntRect monitorRect,
        IntPtr overlayHwnd,
        IntPtr tooltipHwnd)
    {
        try
        {
            if (Win32Interop.SHQueryUserNotificationState(out var state) == 0)
            {
                if (state is Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY
                    or Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                    or Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Ignore shell notification state errors and fall back to foreground rect inspection.
        }

        IntPtr fgHwnd = Win32Interop.GetForegroundWindow();
        if (fgHwnd == IntPtr.Zero ||
            fgHwnd == taskbarHwnd ||
            fgHwnd == overlayHwnd ||
            fgHwnd == tooltipHwnd ||
            !Win32Interop.IsWindowVisible(fgHwnd) ||
            Win32Interop.IsIconic(fgHwnd))
        {
            return false;
        }

        var className = new StringBuilder(64);
        Win32Interop.GetClassName(fgHwnd, className, className.Capacity);
        string cls = className.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        IntPtr fgMonitor = Win32Interop.MonitorFromWindow(fgHwnd, Win32Interop.MONITOR_DEFAULTTONEAREST);
        if (fgMonitor != taskbarMonitor)
        {
            return false;
        }

        if (!Win32Interop.GetWindowRect(fgHwnd, out Win32Interop.RECT fgRect))
        {
            return false;
        }

        return DockLayoutCalculator.IsWindowCoveringMonitor(fgRect.ToIntRect(), monitorRect);
    }
}

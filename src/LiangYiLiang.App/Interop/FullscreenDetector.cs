using System;
using System.Runtime.InteropServices;
using System.Text;
using Drawing = System.Drawing;

namespace LiangYiLiang.App.Interop;

/// <summary>Detects when another application owns a monitor-covering foreground window (game, video, etc.).</summary>
internal static class FullscreenDetector
{
    private const int DwmwaCloaked = 14;

    public static bool IsAnotherAppFullscreen(IntPtr ourWindowHandle)
    {
        try
        {
            var foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == ourWindowHandle || !IsWindowVisible(foreground))
            {
                return false;
            }

            GetWindowThreadProcessId(foreground, out var processId);
            if (processId == Environment.ProcessId)
            {
                return false;
            }

            var className = new StringBuilder(128);
            if (GetClassName(foreground, className, className.Capacity) > 0)
            {
                var name = className.ToString();
                if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                {
                    return false;
                }
            }

            try
            {
                if (DwmGetWindowAttribute(foreground, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                {
                    return false;
                }
            }
            catch (Exception)
            {
                // Older Windows versions may not expose the cloaking attribute.
            }

            if (!GetWindowRect(foreground, out var windowRect))
            {
                return false;
            }

            var monitor = MonitorFromWindow(foreground, 2); // MONITOR_DEFAULTTONEAREST
            if (monitor == IntPtr.Zero)
            {
                return false;
            }

            var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref monitorInfo))
            {
                return false;
            }

            return CoversMonitor(
                new Drawing.Rectangle(windowRect.Left, windowRect.Top, windowRect.Right - windowRect.Left, windowRect.Bottom - windowRect.Top),
                new Drawing.Rectangle(
                    monitorInfo.Monitor.Left,
                    monitorInfo.Monitor.Top,
                    monitorInfo.Monitor.Right - monitorInfo.Monitor.Left,
                    monitorInfo.Monitor.Bottom - monitorInfo.Monitor.Top));
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static bool CoversMonitor(Drawing.Rectangle window, Drawing.Rectangle monitor)
    {
        const int tolerance = 2;
        return window.Left <= monitor.Left + tolerance
            && window.Top <= monitor.Top + tolerance
            && window.Right >= monitor.Right - tolerance
            && window.Bottom >= monitor.Bottom - tolerance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public MonitorRect Monitor;
        public MonitorRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);
}

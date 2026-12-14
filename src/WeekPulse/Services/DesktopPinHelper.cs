using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WeekPulse.Services;

public static class DesktopPinHelper
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;

    private const int WmWindowPosChanging = 0x0046;
    private const int WmSysCommand = 0x0112;
    private const int ScMinimize = 0xF020;

    private static readonly IntPtr HwndBottom = new(1);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public static void ApplyToolWindowStyle(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        int exStyle = GetWindowLong(hwnd, GwlExStyle);
        int nextStyle = (exStyle | WsExToolWindow) & ~WsExAppWindow;
        if (nextStyle != exStyle)
        {
            SetWindowLong(hwnd, GwlExStyle, nextStyle);
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
    }

    public static void SendToDesktopBottom(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public static HwndSourceHook AttachDesktopPin(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        ApplyToolWindowStyle(window);

        HwndSourceHook hook = (IntPtr _, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WmSysCommand && (wParam.ToInt64() & 0xFFF0) == ScMinimize)
            {
                handled = true;
                return IntPtr.Zero;
            }

            if (msg == WmWindowPosChanging && lParam != IntPtr.Zero)
            {
                WindowPos pos = Marshal.PtrToStructure<WindowPos>(lParam);

                // Defend against Win+D pushing the desktop widget off-screen (-32000, -32000)
                if (pos.x <= -30000 || pos.y <= -30000)
                {
                    pos.flags |= SwpNoMove | SwpNoSize;
                }

                // Force Z-order strictly to bottom so widget never floats above normal apps
                pos.hwndInsertAfter = HwndBottom;
                pos.flags &= ~SwpNoZOrder;

                Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
            }

            return IntPtr.Zero;
        };

        HwndSource.FromHwnd(hwnd)?.AddHook(hook);
        SendToDesktopBottom(window);
        return hook;
    }
}

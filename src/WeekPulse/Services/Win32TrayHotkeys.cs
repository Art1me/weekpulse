using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WinForms = System.Windows.Forms;

namespace WeekPulse.Services;

public sealed class Win32TrayHotkeys : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyToggleWindow = 1001;

    private const uint ModAlt = 0x0001;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNorepeat = 0x4000;
    private const uint VkW = 0x57;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private WinForms.NotifyIcon? _notifyIcon;
    private Icon? _trayIcon;

    public string WindowHotkeyLabel { get; private set; } = "Win+Alt+W";

    public event Action? ToggleWindowRequested;
    public event Action? ShowFullRequested;
    public event Action? ShowWidgetRequested;
    public event Action? HideRequested;
    public event Action? ExitRequested;

    public void Initialize(Window window)
    {
        var helper = new WindowInteropHelper(window);
        _hwnd = helper.EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        if (RegisterHotKey(_hwnd, HotkeyToggleWindow, ModWin | ModAlt | ModNorepeat, VkW))
        {
            WindowHotkeyLabel = "Win+Alt+W";
        }
        else if (RegisterHotKey(_hwnd, HotkeyToggleWindow, ModAlt | ModShift | ModNorepeat, VkW))
        {
            WindowHotkeyLabel = "Alt+Shift+W";
        }

        InitTrayIcon();
    }

    private void InitTrayIcon()
    {
        _trayIcon = CreateBrandIcon();

        var menu = new WinForms.ContextMenuStrip();

        var mWidget = new WinForms.ToolStripMenuItem("Виджет на рабочем столе");
        mWidget.Click += (_, _) => ShowWidgetRequested?.Invoke();
        menu.Items.Add(mWidget);

        var mFull = new WinForms.ToolStripMenuItem($"Полное расписание ({WindowHotkeyLabel})");
        mFull.Click += (_, _) => ShowFullRequested?.Invoke();
        menu.Items.Add(mFull);

        var mHide = new WinForms.ToolStripMenuItem("Скрыть в трей");
        mHide.Click += (_, _) => HideRequested?.Invoke();
        menu.Items.Add(mHide);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var mExit = new WinForms.ToolStripMenuItem("Выход");
        mExit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(mExit);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = $"WeekPulse ({WindowHotkeyLabel})",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => ToggleWindowRequested?.Invoke();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyToggleWindow)
            {
                handled = true;
                ToggleWindowRequested?.Invoke();
            }
        }
        return IntPtr.Zero;
    }

    private static Icon CreateBrandIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bg = new LinearGradientBrush(
            new Rectangle(2, 2, 28, 28),
            Color.FromArgb(255, 192, 158, 255),
            Color.FromArgb(255, 124, 92, 250),
            45f
        );
        g.FillEllipse(bg, 2, 2, 28, 28);

        using var pen = new Pen(Color.White, 3.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, 9, 17, 14, 22);
        g.DrawLine(pen, 14, 22, 23, 11);

        IntPtr hicon = bmp.GetHicon();
        try
        {
            using var raw = Icon.FromHandle(hicon);
            return (Icon)raw.Clone();
        }
        finally
        {
            DestroyIcon(hicon);
        }
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotkeyToggleWindow);
        }
        _hwndSource?.RemoveHook(WndProc);

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _trayIcon?.Dispose();
        _trayIcon = null;
    }
}

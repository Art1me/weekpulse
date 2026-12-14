using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WeekPulseWidget;

internal static class Program
{
    private const string ShowWidgetEventName = @"Local\WeekPulse_ShowWidget_Event";
    private const string DefaultFallbackExe = @"D:\Dev\Projects\weekpulse\src\WeekPulse\bin\Release\net8.0-windows\WeekPulse.exe";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [STAThread]
    private static int Main()
    {
        if (EventWaitHandle.TryOpenExisting(ShowWidgetEventName, out var showWidgetEvent))
        {
            using (showWidgetEvent)
            {
                showWidgetEvent.Set();
            }
            return 0;
        }

        string? exePath = ResolveMainExePath(AppContext.BaseDirectory);
        if (exePath is null)
        {
            MessageBoxW(
                IntPtr.Zero,
                $"Не найден файл WeekPulse.exe.\nОжидаемое расположение:\n{DefaultFallbackExe}",
                "WeekPulse Виджет",
                0x00000010 // MB_ICONERROR
            );
            return 1;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = "--mode widget",
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
            UseShellExecute = false,
        });

        return 0;
    }

    public static string? ResolveMainExePath(string baseDir)
    {
        string[] candidates =
        [
            Path.Combine(baseDir, "src", "WeekPulse", "bin", "Release", "net8.0-windows", "WeekPulse.exe"),
            Path.Combine(baseDir, "WeekPulse.exe"),
            Path.Combine(baseDir, "bin", "Release", "net8.0-windows", "WeekPulse.exe"),
            DefaultFallbackExe,
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}

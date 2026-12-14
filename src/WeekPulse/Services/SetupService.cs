using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WeekPulse.Services;

public sealed record InstallOptions(
    string InstallDir,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcut,
    bool EnableAutostart,
    bool RegisterWindowsIntegration = true
);

public sealed record InstallResult(
    string InstalledExePath,
    string? DesktopShortcutPath,
    string? StartMenuShortcutPath
);

public static class SetupService
{
    private const string AppName = "WeekPulse";
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WeekPulse";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    public static InstallResult Install(string sourceExePath, InstallOptions options)
    {
        if (string.IsNullOrWhiteSpace(sourceExePath) || !File.Exists(sourceExePath))
        {
            throw new FileNotFoundException("Не найден исходный исполняемый файл WeekPulse.", sourceExePath);
        }
        if (string.IsNullOrWhiteSpace(options.InstallDir))
        {
            throw new ArgumentException("Папка установки не может быть пустой.", nameof(options));
        }

        StopOtherWeekPulseInstances();

        string installDir = Path.GetFullPath(options.InstallDir.Trim());
        Directory.CreateDirectory(installDir);

        string targetExe = Path.Combine(installDir, $"{AppName}.exe");
        string fullSource = Path.GetFullPath(sourceExePath);
        if (!string.Equals(fullSource, targetExe, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(fullSource, targetExe, overwrite: true);
        }

        string? desktopLnk = null;
        if (options.CreateDesktopShortcut)
        {
            desktopLnk = DesktopShortcutPath;
            CreateShortcut(desktopLnk, targetExe, "--mode widget", installDir, "WeekPulse — виджет расписания и задач");
        }

        string? startMenuLnk = null;
        if (options.CreateStartMenuShortcut)
        {
            startMenuLnk = StartMenuShortcutPath;
            CreateShortcut(startMenuLnk, targetExe, "--mode widget", installDir, "WeekPulse — виджет расписания и задач");
        }

        if (options.RegisterWindowsIntegration)
        {
            using (var runKey = Registry.CurrentUser.CreateSubKey(RunRegistryPath))
            {
                if (options.EnableAutostart)
                {
                    runKey?.SetValue(AppName, $"\"{targetExe}\" --mode widget");
                }
                else
                {
                    runKey?.DeleteValue(AppName, throwOnMissingValue: false);
                }
            }

            using var uninstallKey = Registry.CurrentUser.CreateSubKey(UninstallRegistryPath);
            if (uninstallKey is not null)
            {
                long sizeKb = Math.Max(1024, new FileInfo(targetExe).Length / 1024);
                uninstallKey.SetValue("DisplayName", AppName);
                uninstallKey.SetValue("DisplayVersion", "1.0.0");
                uninstallKey.SetValue("Publisher", AppName);
                uninstallKey.SetValue("InstallLocation", installDir);
                uninstallKey.SetValue("DisplayIcon", $"{targetExe},0");
                uninstallKey.SetValue("UninstallString", $"\"{targetExe}\" --uninstall");
                uninstallKey.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
                uninstallKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                uninstallKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        return new InstallResult(targetExe, desktopLnk, startMenuLnk);
    }

    public static void Uninstall(string installDir, bool removeUserData, bool removeWindowsIntegration = true)
    {
        StopOtherWeekPulseInstances();

        string normalizedDir = Path.GetFullPath(installDir.Trim());

        if (removeWindowsIntegration)
        {
            TryDeleteFile(DesktopShortcutPath);
            TryDeleteFile(StartMenuShortcutPath);

            using (var runKey = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true))
            {
                runKey?.DeleteValue(AppName, throwOnMissingValue: false);
            }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryPath, throwOnMissingSubKey: false);
        }

        if (removeUserData)
        {
            string dataDir = Path.Combine(normalizedDir, "data");
            if (Directory.Exists(dataDir))
            {
                Directory.Delete(dataDir, recursive: true);
            }

            string localAppData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppName,
                "data"
            );
            if (!string.Equals(Path.GetFullPath(dataDir), Path.GetFullPath(localAppData), StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(localAppData))
            {
                Directory.Delete(localAppData, recursive: true);
            }
        }

        if (removeWindowsIntegration)
        {
            string targetExe = Path.Combine(normalizedDir, $"{AppName}.exe");
            string currentExe = Path.GetFullPath(Environment.ProcessPath ?? string.Empty);
            if (string.Equals(currentExe, targetExe, StringComparison.OrdinalIgnoreCase))
            {
                string removeDirCmd = removeUserData
                    ? $" & rmdir /s /q \"{normalizedDir}\""
                    : $" & rmdir \"{normalizedDir}\"";
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/C timeout /t 2 /nobreak >nul & del /f /q \"{targetExe}\"{removeDirCmd}",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    UseShellExecute = false,
                });
            }
            else if (File.Exists(targetExe))
            {
                TryDeleteFile(targetExe);
            }
        }
    }

    public static void CreateShortcut(
        string shortcutPath,
        string targetExePath,
        string arguments,
        string workingDirectory,
        string description)
    {
        string? parent = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            throw new InvalidOperationException("COM-компонент WScript.Shell недоступен");
        }

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            try
            {
                shortcut.TargetPath = targetExePath;
                shortcut.Arguments = arguments;
                shortcut.WorkingDirectory = workingDirectory;
                shortcut.Description = description;
                shortcut.IconLocation = $"{targetExePath},0";
                shortcut.Save();
            }
            finally
            {
                if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            }
        }
        finally
        {
            if (Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }

    private static void StopOtherWeekPulseInstances()
    {
        int currentPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcessesByName(AppName))
        {
            using (proc)
            {
                if (proc.Id == currentPid) continue;
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
                catch
                {
                    // Ignore already exited processes
                }
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore locked/missing file on cleanup
        }
    }
}
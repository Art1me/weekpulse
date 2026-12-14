using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using WeekPulse.Views;

namespace WeekPulse;

public partial class App : System.Windows.Application
{
    public const string ShowWidgetEventName = @"Local\WeekPulse_ShowWidget_Event";
    public const string ShowFullEventName = @"Local\WeekPulse_ShowFull_Event";
    public static string CurrentTheme { get; private set; } = "light";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWidgetEvent;
    private EventWaitHandle? _showFullEvent;
    private EventWaitHandle? _exitEvent;
    private Thread? _ipcThread;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool isUninstall = e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        bool isSetup = e.Args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase))
            || Path.GetFileName(Environment.ProcessPath ?? string.Empty).Contains("setup", StringComparison.OrdinalIgnoreCase);

        if (isUninstall || isSetup)
        {
            ApplyTheme("light");
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var setupWindow = new SetupWindow(isUninstall ? SetupWindowMode.Uninstall : SetupWindowMode.Install);
            MainWindow = setupWindow;
            setupWindow.Show();
            return;
        }

        bool forceAuth = e.Args.Any(a => a.Equals("--auth", StringComparison.OrdinalIgnoreCase));
        string? startModeArg = null;
        string? dbPathOverride = null;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--mode", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                startModeArg = e.Args[i + 1].ToLowerInvariant();
            }
            else if (e.Args[i].Equals("--db", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                dbPathOverride = e.Args[i + 1];
            }
        }

        bool isIsolatedDb = !string.IsNullOrWhiteSpace(dbPathOverride);
        string mutexName = isIsolatedDb
            ? $"WeekPulse_Isolated_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dbPathOverride!))))[..12]}"
            : "WeekPulse_SingleInstance_Mutex";

        _singleInstanceMutex = new Mutex(true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!isIsolatedDb)
            {
                string signalName = startModeArg == "full" ? ShowFullEventName : ShowWidgetEventName;
                if (EventWaitHandle.TryOpenExisting(signalName, out var targetEvent))
                {
                    using (targetEvent)
                    {
                        targetEvent.Set();
                    }
                }
            }
            Shutdown();
            return;
        }

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string dbPath = isIsolatedDb ? Path.GetFullPath(dbPathOverride!) : ResolveDbPath(baseDir);

        var db = new WeekPulseDb(dbPath);
        db.InitializeAndSeed();

        ApplyTheme(db.GetPrefs().Theme);

        SyncConfig syncCfg = db.GetSyncConfig();
        if (forceAuth || (!syncCfg.IsSignedIn && !syncCfg.AuthPromptSeen))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var authWindow = new AuthWindow(db, new SyncService(db));
            bool? proceed = authWindow.ShowDialog();
            if (proceed != true)
            {
                Shutdown();
                return;
            }
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;

        var mainWindow = new MainWindow(db, startModeArg);
        MainWindow = mainWindow;

        if (!isIsolatedDb)
        {
            _showWidgetEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWidgetEventName);
            _showFullEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowFullEventName);
            _exitEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
            _ipcThread = new Thread(() =>
            {
                WaitHandle[] handles = [_showWidgetEvent, _showFullEvent, _exitEvent];
                while (true)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 2 || idx == WaitHandle.WaitTimeout) break;
                    string mode = idx == 1 ? "full" : "widget";
                    mainWindow.Dispatcher.BeginInvoke(() => mainWindow.ShowInMode(mode));
                }
            })
            {
                IsBackground = true,
                Name = "WeekPulse_IPC",
            };
            _ipcThread.Start();
        }

        mainWindow.Show();
    }

    public static void ApplyTheme(string theme)
    {
        string normalized = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        CurrentTheme = normalized;

        var dicts = Current?.Resources.MergedDictionaries;
        if (dicts is null || dicts.Count == 0) return;

        string uri = normalized == "dark" ? "Themes/DarkGlass.xaml" : "Themes/LightGlass.xaml";
        dicts[0] = new ResourceDictionary { Source = new Uri(uri, UriKind.Relative) };
    }

    private static string ResolveDbPath(string baseDir)
    {
        // Prefer repository root data\weekpulse.db when running from bin\Release\net8.0-windows
        var dir = new DirectoryInfo(baseDir);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WeekPulse.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "WeekPulse.csproj")))
            {
                string rootCandidate = File.Exists(Path.Combine(dir.FullName, "WeekPulse.sln"))
                    ? dir.FullName
                    : dir.Parent?.Parent?.FullName ?? dir.FullName;
                return Path.Combine(rootCandidate, "data", "weekpulse.db");
            }
            dir = dir.Parent;
        }

        string portableDataDir = Path.Combine(baseDir, "data");
        if (IsDirectoryWritable(portableDataDir))
        {
            return Path.Combine(portableDataDir, "weekpulse.db");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WeekPulse",
            "data",
            "weekpulse.db"
        );
    }

    private static bool IsDirectoryWritable(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            string probe = Path.Combine(dataDir, $".write_probe_{Guid.NewGuid():N}");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exitEvent?.Set();
        _showWidgetEvent?.Dispose();
        _showFullEvent?.Dispose();
        _exitEvent?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using TextBox = System.Windows.Controls.TextBox;

namespace WeekPulse.Views;

public partial class MainWindow : Window
{
    private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

    private sealed record TimelineBlockRef(
        bool IsClass,
        long Id,
        int DayIndex,
        DateOnly Date,
        int StartMin,
        int EndMin,
        string Title,
        ClassScheduleItem? ClassItem,
        SlotTask? TaskItem
    );

    private sealed class DragSession
    {
        public required TimelineBlockRef Block { get; init; }
        public required bool IsResizing { get; init; }
        public required Point StartPoint { get; init; }
        public required double GrabOffsetY { get; init; }
        public required int DurationMinutes { get; init; }
        public bool HasMoved { get; set; }
        public int SnappedDayIdx { get; set; }
        public int SnappedStartMin { get; set; }
        public int SnappedEndMin { get; set; }
        public Border? GhostBorder { get; set; }
        public TextBlock? GhostLabel { get; set; }
    }

    private const double PixelsPerHour = 64.0;
    private const double PixelsPerMinute = PixelsPerHour / 60.0;

    private readonly WeekPulseDb _db;
    private readonly SyncService _syncService;
    private readonly Win32TrayHotkeys _trayHotkeys;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _toastAutoHideTimer;
    private readonly DispatcherTimer _syncDebounceTimer;
    private readonly DispatcherTimer _syncPollTimer;
    private bool _isCloudSyncSignedIn;

    private AppPrefs _prefs;
    private DateOnly _today;
    private DateOnly _viewingWeekMonday;
    private string _activeTab = "week"; // week | boards | today
    private string _boardFilter = "all"; // all | study | work | life
    private bool _isExiting;
    private bool _isEditMode;
    private bool _widgetTodayExpanded;
    private long? _armedDeleteBoardId;
    private DragSession? _dragSession;
    private System.Windows.Interop.HwndSourceHook? _desktopPinHook;

    private int _gridStartMin = 8 * 60;
    private int _gridEndMin = 22 * 60 + 30;
    private List<TimelineBlockRef> _timelineBlocks = [];

    public MainWindow(WeekPulseDb db, string? startModeArg = null)
    {
        InitializeComponent();

        _db = db;
        _prefs = _db.GetPrefs();
        _prefs.ShowSunday = true;
        _prefs.AlwaysOnTop = false;
        if (startModeArg is "widget" or "full")
        {
            _prefs.WindowMode = startModeArg;
            _db.SavePrefs(_prefs);
        }

        _today = DateOnly.FromDateTime(DateTime.Now);
        _viewingWeekMonday = RecurrenceService.MondayOfWeek(_today);

        _trayHotkeys = new Win32TrayHotkeys();
        _trayHotkeys.ToggleWindowRequested += () => Dispatcher.Invoke(ToggleWindowOrShow);
        _trayHotkeys.ShowFullRequested += () => Dispatcher.Invoke(() => ShowInMode("full"));
        _trayHotkeys.ShowWidgetRequested += () => Dispatcher.Invoke(() => ShowInMode("widget"));
        _trayHotkeys.HideRequested += () => Dispatcher.Invoke(HideToTray);
        _trayHotkeys.ExitRequested += () => Dispatcher.Invoke(ExitApplication);

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _clockTimer.Tick += (_, _) => OnClockTick();

        _toastAutoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastAutoHideTimer.Tick += (_, _) =>
        {
            _toastAutoHideTimer.Stop();
            if (!_isEditMode && _dragSession is null)
            {
                ToastBanner.Visibility = Visibility.Collapsed;
            }
        };

        _syncService = new SyncService(_db);
        _isCloudSyncSignedIn = _db.GetSyncConfig().IsSignedIn;
        _syncDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _syncDebounceTimer.Tick += (_, _) =>
        {
            _syncDebounceTimer.Stop();
            _ = TriggerCloudSyncAsync(interactive: false);
        };
        _syncPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _syncPollTimer.Tick += (_, _) => _ = TriggerCloudSyncAsync(interactive: false);
        _db.LocalDataChanged += () => _ = Dispatcher.BeginInvoke(ScheduleCloudSyncDebounce);

        SourceInitialized += OnWindowSourceInitialized;
        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        _desktopPinHook = DesktopPinHelper.AttachDesktopPin(this);
        _trayHotkeys.Initialize(this);
        ApplyWindowMode(_prefs.WindowMode, saveCoords: false);
        ApplyGlassOpacity();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _clockTimer.Start();
        _syncPollTimer.Start();
        UpdateInnerShellClip();
        RenderAll();
        _ = MaybeAutoSyncTpuAsync();
        _ = TriggerCloudSyncAsync(interactive: false);
    }

    private void ScheduleCloudSyncDebounce()
    {
        if (!_isCloudSyncSignedIn) return;
        _syncDebounceTimer.Stop();
        _syncDebounceTimer.Start();
    }

    private async Task TriggerCloudSyncAsync(bool interactive)
    {
        SyncConfig cfg = _db.GetSyncConfig();
        _isCloudSyncSignedIn = cfg.IsSignedIn;
        if (!cfg.IsSignedIn) return;
        try
        {
            SyncResult res = await _syncService.SyncNowAsync();
            if (res.ChangedLocalData && _dragSession is null && !_isEditMode)
            {
                RenderAll();
            }
            if (interactive)
            {
                ShowToast($"Синхронизировано (v{res.NewCursor})", isSuccess: true);
            }
        }
        catch (Exception ex)
        {
            _isCloudSyncSignedIn = _db.GetSyncConfig().IsSignedIn;
            if (interactive)
            {
                ShowToast($"Ошибка синхронизации: {ex.Message}", isSuccess: false);
            }
        }
    }

    private void InnerShellGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateInnerShellClip();

    private void UpdateInnerShellClip()
    {
        double w = InnerShellGrid.ActualWidth;
        double h = InnerShellGrid.ActualHeight;
        if (w <= 2 || h <= 2) return;
        const double radius = 26.5;
        InnerShellGrid.Clip = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
    }

    private async Task MaybeAutoSyncTpuAsync()
    {
        if (string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl)) return;

        var classes = _db.GetAllClasses();
        bool hasAnyTpu = classes.Any(c => c.Source == "tpu");
        bool hasEscapedQuotes = classes.Any(c => c.Source == "tpu" && c.Title.Contains("\\\"", StringComparison.Ordinal));
        bool needsSync = string.IsNullOrWhiteSpace(_prefs.TpuLastSyncIso) || !hasAnyTpu || hasEscapedQuotes;
        if (!needsSync && DateTime.TryParse(_prefs.TpuLastSyncIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime last))
        {
            needsSync = (DateTime.Now - last).TotalHours >= 6;
        }

        if (needsSync)
        {
            await SyncTpuScheduleAsync(_prefs.TpuScheduleUrl, interactive: false);
        }
    }

    private async Task SyncTpuScheduleAsync(string url, bool interactive, bool replaceAllTpu = false)
    {
        try
        {
            BtnSyncTpu.IsEnabled = false;
            BtnSyncTpu.Content = "↻ Загрузка…";
            var res = await TpuScheduleService.SyncFromUrlAsync(url);
            string syncIso = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);
            _db.ReplaceTpuClasses(res.Classes, res.ParityAnchorMonday, res.ParityAnchorIsEven, syncIso, replaceAllTpu);
            _prefs = _db.GetPrefs();
            if (string.IsNullOrWhiteSpace(_prefs.TpuGroupName) && !string.IsNullOrWhiteSpace(res.GroupLabel))
            {
                _prefs.TpuGroupName = res.GroupLabel;
                _db.SavePrefs(_prefs);
            }

            // If currently displayed week has no TPU classes, auto-jump to the nearest imported TPU week
            string parity = CurrentViewingParity();
            var allClasses = _db.GetAllClasses();
            bool currentWeekHasTpu = Enumerable.Range(0, 7).Any(d =>
            {
                DateOnly dt = _viewingWeekMonday.AddDays(d);
                return allClasses.Any(c => c.Source == "tpu" && RecurrenceService.ClassAppliesToDate(c, dt, parity));
            });

            if (!currentWeekHasTpu && res.Classes.Count > 0)
            {
                var parsedDates = res.Classes
                    .Select(c => DateOnly.TryParseExact(c.ExactDateIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (DateOnly?)d : null)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .OrderBy(d => d)
                    .ToList();
                if (parsedDates.Count > 0)
                {
                    DateOnly targetDate = parsedDates.FirstOrDefault(d => d >= _today);
                    if (targetDate == default) targetDate = parsedDates[0];
                    _viewingWeekMonday = RecurrenceService.MondayOfWeek(targetDate);
                }
            }

            RenderAll();

            if (interactive || res.Classes.Count > 0)
            {
                var firstIso = res.Classes.Select(c => c.ExactDateIso).Where(s => !string.IsNullOrWhiteSpace(s)).OrderBy(s => s).FirstOrDefault();
                var lastIso = res.Classes.Select(c => c.ExactDateIso).Where(s => !string.IsNullOrWhiteSpace(s)).OrderByDescending(s => s).FirstOrDefault();
                string span = DateOnly.TryParse(firstIso, out var fd) && DateOnly.TryParse(lastIso, out var ld)
                    ? $" ({fd:dd.MM}–{ld:dd.MM})"
                    : string.Empty;
                ShowToast($"ТПУ {res.GroupLabel}: загружено {res.Classes.Count} занятий{span}", isSuccess: true);
            }
        }
        catch (Exception ex)
        {
            if (interactive)
            {
                ShowToast($"Ошибка загрузки ТПУ: {ex.Message}", isSuccess: false);
            }
        }
        finally
        {
            BtnSyncTpu.IsEnabled = true;
            BtnSyncTpu.Content = "↻ ТПУ";
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            if (_prefs.WindowMode == "full")
            {
                ShowInMode("widget");
            }
            return;
        }

        SaveWidgetPositionIfNeeded();
        _clockTimer.Stop();
        _toastAutoHideTimer.Stop();
        _syncDebounceTimer.Stop();
        _syncPollTimer.Stop();
        if (_isCloudSyncSignedIn)
        {
            try
            {
                Task.Run(() => _syncService.SyncNowAsync()).Wait(TimeSpan.FromSeconds(1.5));
            }
            catch
            {
                // Best-effort sync before exit
            }
        }
        _trayHotkeys.Dispose();
    }

    private void ExitApplication()
    {
        _isExiting = true;
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void HideToTray()
    {
        SaveWidgetPositionIfNeeded();
        Hide();
    }

    private void ToggleWindowOrShow()
    {
        if (!IsVisible)
        {
            ShowInMode(_prefs.WindowMode);
            return;
        }
        string next = _prefs.WindowMode == "full" ? "widget" : "full";
        ShowInMode(next);
    }

    public void ShowInMode(string mode)
    {
        if (_prefs.WindowMode == "widget" && mode == "full")
        {
            SaveWidgetPositionIfNeeded();
        }
        _prefs.WindowMode = mode == "full" ? "full" : "widget";
        _db.SavePrefs(_prefs);
        ApplyWindowMode(_prefs.WindowMode, saveCoords: false);
        Show();
        WindowState = WindowState.Normal;
        DesktopPinHelper.SendToDesktopBottom(this);
        RenderAll();
    }

    private void SaveWidgetPositionIfNeeded()
    {
        if (_prefs.WindowMode == "widget" && IsVisible && WindowState == WindowState.Normal)
        {
            _prefs.WidgetLeft = Left;
            _prefs.WidgetTop = Top;
            _db.SavePrefs(_prefs);
        }
    }

    private void ApplyWindowMode(string mode, bool saveCoords)
    {
        if (saveCoords) SaveWidgetPositionIfNeeded();

        var work = SystemParameters.WorkArea;
        if (mode == "full")
        {
            Width = Math.Min(1380, Math.Max(1040, work.Width - 28));
            Height = Math.Min(820, Math.Max(620, work.Height - 28));
            Left = work.Left + Math.Max(0, (work.Width - Width) / 2);
            Top = work.Top + Math.Max(0, (work.Height - Height) / 2);
            WidgetRoot.Visibility = Visibility.Collapsed;
            FullRoot.Visibility = Visibility.Visible;
            ToastBanner.Margin = new Thickness(16, 0, 16, 18);
        }
        else
        {
            Width = 366;
            Height = Math.Min(560, Math.Max(460, work.Height - 36));
            if (_prefs.WidgetLeft.HasValue && _prefs.WidgetTop.HasValue)
            {
                Left = Math.Clamp(_prefs.WidgetLeft.Value, work.Left, work.Right - Width);
                Top = Math.Clamp(_prefs.WidgetTop.Value, work.Top, work.Bottom - Height);
            }
            else
            {
                Left = work.Right - Width - 20;
                Top = work.Top + 20;
            }
            FullRoot.Visibility = Visibility.Collapsed;
            WidgetRoot.Visibility = Visibility.Visible;
            ToastBanner.Margin = new Thickness(14, 0, 14, 72);
        }

        // Strict desktop-pinned mode: never in taskbar, never topmost
        ShowInTaskbar = false;
        Topmost = false;
        DesktopPinHelper.ApplyToolWindowStyle(this);
        DesktopPinHelper.SendToDesktopBottom(this);
        Dispatcher.BeginInvoke(UpdateInnerShellClip, DispatcherPriority.Loaded);
    }

    private void ApplyGlassOpacity()
    {
        OuterShell.Opacity = Math.Clamp(_prefs.GlassOpacity, 0.74, 0.98);
    }

    private void OnClockTick()
    {
        var nowDate = DateOnly.FromDateTime(DateTime.Now);
        if (nowDate != _today)
        {
            _today = nowDate;
            _viewingWeekMonday = RecurrenceService.MondayOfWeek(_today);
        }
        RenderWidgetHeaderAndNow();
    }

    // =========================================================================
    // RENDERING
    // =========================================================================
    private void RenderAll()
    {
        RenderWidget();
        RenderFullHeader();
        if (_activeTab == "week") RenderTabWeek();
        else if (_activeTab == "boards") RenderTabBoards();
        else RenderTabToday();
    }

    private string CurrentViewingParity()
    {
        DateOnly anchor = DateOnly.ParseExact(_prefs.ParityAnchorMondayIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return RecurrenceService.GetWeekParity(_viewingWeekMonday, anchor, _prefs.ParityAnchorIsEven);
    }

    private string TodayParity()
    {
        DateOnly anchor = DateOnly.ParseExact(_prefs.ParityAnchorMondayIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return RecurrenceService.GetWeekParity(_today, anchor, _prefs.ParityAnchorIsEven);
    }

    private sealed record DayScheduleEntry(
        int StartMin,
        int EndMin,
        string Title,
        string Subtitle,
        bool IsClass,
        bool IsDone,
        string Sticker,
        ClassScheduleItem? ClassItem,
        SlotTask? TaskItem
    );

    private List<DayScheduleEntry> GetDayScheduleEntries(DateOnly date, string parity)
    {
        string dateIso = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var entries = new List<DayScheduleEntry>();

        foreach (var c in _db.GetAllClasses())
        {
            if (!RecurrenceService.ClassAppliesToDate(c, date, parity)) continue;
            var (sMin, eMin) = RecurrenceService.GetEffectiveRange(c);
            string sub = string.Join(" · ", new[] { c.Room, c.Teacher }.Where(x => !string.IsNullOrWhiteSpace(x)));
            entries.Add(new DayScheduleEntry(sMin, eMin, c.Title, sub, IsClass: true, IsDone: false, c.Sticker, c, null));
        }

        foreach (var t in _db.GetSlotTasksInRange(date, date))
        {
            if (t.DateIso != dateIso) continue;
            var (sMin, eMin) = RecurrenceService.GetEffectiveRange(t);
            entries.Add(new DayScheduleEntry(sMin, eMin, t.Title, "Запланированное дело", IsClass: false, t.IsDone, t.Sticker, null, t));
        }

        return entries
            .OrderBy(e => e.StartMin)
            .ThenBy(e => e.IsDone)
            .ThenBy(e => e.IsClass ? 1 : 0)
            .ToList();
    }

    private void RenderWidgetHeaderAndNow()
    {
        var nowDt = DateTime.Now;
        var nowTime = TimeOnly.FromDateTime(nowDt);
        int nowMin = RecurrenceService.ToMinutes(nowTime);
        string todayParity = TodayParity();

        TxtWidgetClock.Text = nowDt.ToString("HH:mm", CultureInfo.InvariantCulture);
        string wdName = ScheduleDefaults.DayFulls[RecurrenceService.ToMondayZeroWeekday(_today.DayOfWeek)];
        TxtWidgetDate.Text = $"{wdName}, {_today.ToString("d MMM", RuCulture)} · ";
        TxtWidgetParity.Text = todayParity == "even" ? "Чётная" : "Нечётная";

        var entries = GetDayScheduleEntries(_today, todayParity);
        var activeEntry = entries
            .Where(e => nowMin >= e.StartMin && nowMin < e.EndMin)
            .OrderBy(e => e.IsDone)
            .ThenByDescending(e => e.IsClass ? 0 : 1)
            .FirstOrDefault();

        var upcoming = entries
            .Where(e => e.StartMin > nowMin && !e.IsDone)
            .OrderBy(e => e.StartMin)
            .ToList();

        int curSlot = RecurrenceService.GetCurrentSlotIndex(nowTime);

        if (activeEntry is not null)
        {
            int pct = RecurrenceService.GetRangeProgressPercent(nowMin, activeEntry.StartMin, activeEntry.EndMin);
            int left = RecurrenceService.GetRangeMinutesRemaining(nowMin, activeEntry.EndMin);

            TxtWidgetNowSlot.Text = $"СЕЙЧАС · {RecurrenceService.FormatTimeRange(activeEntry.StartMin, activeEntry.EndMin)}";
            TxtWidgetNowLeft.Text = $"{left} мин";
            TxtWidgetNowTitle.Text = activeEntry.Title;
            TxtWidgetNowRoom.Text = string.IsNullOrWhiteSpace(activeEntry.Subtitle) ? "По расписанию" : activeEntry.Subtitle;
            WidgetNowProgressFill.Width = Math.Max(8, 280.0 * pct / 100.0);
        }
        else if (curSlot >= 0)
        {
            var slotDef = ScheduleDefaults.TimeSlots[curSlot];
            int pct = RecurrenceService.GetSlotProgressPercent(nowTime, curSlot);
            int left = RecurrenceService.GetMinutesRemaining(nowTime, curSlot);

            TxtWidgetNowSlot.Text = $"СЕЙЧАС · {slotDef.Start}–{slotDef.End}";
            TxtWidgetNowLeft.Text = $"{left} мин";
            TxtWidgetNowTitle.Text = "Свободное окно";
            TxtWidgetNowRoom.Text = "Можно закрыть задачи недели";
            WidgetNowProgressFill.Width = Math.Max(8, 280.0 * pct / 100.0);
        }
        else if (upcoming.Count > 0)
        {
            var nextEntry = upcoming[0];
            int waitMin = Math.Max(1, nextEntry.StartMin - nowMin);

            TxtWidgetNowSlot.Text = $"ДАЛЕЕ · {RecurrenceService.FormatMinutes(nextEntry.StartMin)}";
            TxtWidgetNowLeft.Text = $"через {RecurrenceService.FormatDurationRu(waitMin)}";
            TxtWidgetNowTitle.Text = nextEntry.Title;
            TxtWidgetNowRoom.Text = string.IsNullOrWhiteSpace(nextEntry.Subtitle)
                ? RecurrenceService.FormatTimeRange(nextEntry.StartMin, nextEntry.EndMin)
                : nextEntry.Subtitle;
            WidgetNowProgressFill.Width = 0;
        }
        else
        {
            TxtWidgetNowSlot.Text = "СВОБОДНОЕ ВРЕМЯ";
            TxtWidgetNowLeft.Text = "";
            TxtWidgetNowTitle.Text = "Занятий больше нет";
            TxtWidgetNowRoom.Text = "Фокус на задачах дня";
            WidgetNowProgressFill.Width = 0;
        }
    }

    private void RenderWidget()
    {
        RenderWidgetHeaderAndNow();

        string todayParity = TodayParity();
        var todayEntries = GetDayScheduleEntries(_today, todayParity);
        var slotAttachCounts = _db.GetAttachmentCounts("slot_task");
        var classAttachCounts = _db.GetAttachmentCounts("class_item");
        var focusAttachCounts = _db.GetAttachmentCounts("week_focus");

        BtnWidgetTodayToggle.Content = todayEntries.Count > 0
            ? $"Расписание на сегодня ({todayEntries.Count}) {(_widgetTodayExpanded ? "▴" : "▾")}"
            : "На сегодня занятий и дел нет";
        BtnWidgetTodayToggle.IsEnabled = todayEntries.Count > 0;
        BtnWidgetTodayToggle.Opacity = todayEntries.Count > 0 ? 1.0 : 0.72;

        WidgetTodayListPanel.Children.Clear();
        WidgetTodayListPanel.Visibility = _widgetTodayExpanded && todayEntries.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_widgetTodayExpanded)
        {
            foreach (var entry in todayEntries)
            {
                string ownerKind = entry.IsClass ? "class_item" : "slot_task";
                long ownerId = entry.IsClass ? entry.ClassItem!.Id : entry.TaskItem!.Id;
                int attCount = (entry.IsClass ? classAttachCounts : slotAttachCounts).GetValueOrDefault(ownerId);

                var rowCard = new Border
                {
                    Background = entry.IsClass ? GetStickerBrushes(entry.Sticker).Bg : BrushRes("ActiveCardBgBrush"),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(9, 6, 9, 6),
                    Margin = new Thickness(0, 0, 0, 5),
                };

                var rowFg = entry.IsClass ? GetStickerBrushes(entry.Sticker).Fg : BrushRes("TextPrimaryBrush");
                var dock = new DockPanel();

                if (attCount > 0)
                {
                    var attBtn = CreateAttachmentBadgeButton(attCount, rowFg, () => OpenFilesDialog(ownerKind, ownerId, entry.Title), compact: true);
                    DockPanel.SetDock(attBtn, Dock.Right);
                    dock.Children.Add(attBtn);
                }

                var leftStack = new StackPanel { Cursor = entry.IsClass ? Cursors.Arrow : Cursors.Hand };
                leftStack.Children.Add(new TextBlock
                {
                    Text = RecurrenceService.FormatTimeRange(entry.StartMin, entry.EndMin),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = entry.IsClass ? rowFg : BrushRes("AccentBrush"),
                    Opacity = 0.9,
                });
                leftStack.Children.Add(new TextBlock
                {
                    Text = entry.Title,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = rowFg,
                    Opacity = entry.IsDone ? 0.45 : 1.0,
                    TextDecorations = entry.IsDone ? TextDecorations.Strikethrough : null,
                    TextWrapping = TextWrapping.Wrap,
                });
                if (entry.IsClass && !string.IsNullOrWhiteSpace(entry.Subtitle))
                {
                    leftStack.Children.Add(new TextBlock
                    {
                        Text = entry.Subtitle,
                        FontSize = 10,
                        Foreground = rowFg,
                        Opacity = 0.8,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                }

                if (!entry.IsClass && entry.TaskItem is not null)
                {
                    var capturedTask = entry.TaskItem;
                    leftStack.MouseLeftButtonUp += (_, _) =>
                    {
                        _db.SetSlotTaskDone(capturedTask.Id, !capturedTask.IsDone);
                        RenderAll();
                    };
                }

                dock.Children.Add(leftStack);
                rowCard.Child = dock;
                WidgetTodayListPanel.Children.Add(rowCard);
            }
        }

        string weekIso = RecurrenceService.MondayOfWeek(_today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var focus = _db.GetWeekFocus(weekIso);
        int done = focus.Count(x => x.IsDone);
        int total = focus.Count;
        int pct = total > 0 ? (int)Math.Round(done * 100.0 / total) : 0;

        TxtWidgetPct.Text = $"{pct}%";
        TxtWidgetFocusCount.Text = $"{done}/{total}";
        DrawRing(WidgetRingCanvas, 48, 3.5, pct, drawKnob: false);

        WidgetFocusPanel.Children.Clear();
        foreach (var item in focus.Take(5))
        {
            WidgetFocusPanel.Children.Add(BuildWeekFocusRow(item, compact: true, focusAttachCounts.GetValueOrDefault(item.Id)));
        }

        if (focus.Count == 0)
        {
            WidgetFocusPanel.Children.Add(new TextBlock
            {
                Text = "Нажмите «+», чтобы добавить задачу",
                FontSize = 12,
                Foreground = BrushRes("TextMutedBrush"),
                Margin = new Thickness(2, 6, 0, 0),
            });
        }
    }

    private void RenderFullHeader()
    {
        TabBtnWeek.Background = _activeTab == "week" ? BrushRes("ActiveCardBgBrush") : Brushes.Transparent;
        TabBtnBoards.Background = _activeTab == "boards" ? BrushRes("ActiveCardBgBrush") : Brushes.Transparent;
        TabBtnToday.Background = _activeTab == "today" ? BrushRes("ActiveCardBgBrush") : Brushes.Transparent;

        TabWeekView.Visibility = _activeTab == "week" ? Visibility.Visible : Visibility.Collapsed;
        TabBoardsView.Visibility = _activeTab == "boards" ? Visibility.Visible : Visibility.Collapsed;
        TabTodayView.Visibility = _activeTab == "today" ? Visibility.Visible : Visibility.Collapsed;

        DateOnly end = _viewingWeekMonday.AddDays(6);
        TxtCurrentWeekRange.Text = _viewingWeekMonday.Month == end.Month
            ? $"{_viewingWeekMonday.Day} – {end.ToString("d MMM", RuCulture)}"
            : $"{_viewingWeekMonday.ToString("d MMM", RuCulture)} – {end.ToString("d MMM", RuCulture)}";

        string parity = CurrentViewingParity();
        TxtFullParity.Text = parity == "even" ? "Чётная неделя" : "Нечётная неделя";

        bool isOtherWeek = _viewingWeekMonday != RecurrenceService.MondayOfWeek(_today);
        BtnGoToday.Background = isOtherWeek ? BrushRes("PurpleGradBrush") : BrushRes("ActiveCardBgBrush");
        BtnGoToday.Foreground = isOtherWeek ? Brushes.White : BrushRes("AccentBrush");

        BtnEditMode.Content = _isEditMode ? "✓ Готово (перенос вкл)" : "✎ Режим редактирования";
        BtnEditMode.Background = _isEditMode ? BrushRes("PurpleGradBrush") : BrushRes("ActiveCardBgBrush");
        BtnEditMode.Foreground = _isEditMode ? Brushes.White : BrushRes("TextPrimaryBrush");
        TxtWeekGridHint.Text = _isEditMode
            ? "Перетаскивайте блоки по дням и времени (:00 / :30), тяните за низ для длительности"
            : "Пн–Вс · нажмите на пустое время для добавления или включите «Режим редактирования» для переноса";
    }

    private void RenderTabWeek()
    {
        string weekIso = _viewingWeekMonday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var focus = _db.GetWeekFocus(weekIso);
        var focusAttachCounts = _db.GetAttachmentCounts("week_focus");
        TxtFullFocusCount.Text = $"{focus.Count(x => x.IsDone)}/{focus.Count}";

        FullFocusPanel.Children.Clear();
        foreach (var item in focus)
        {
            FullFocusPanel.Children.Add(BuildWeekFocusRow(item, compact: false, focusAttachCounts.GetValueOrDefault(item.Id)));
        }

        // Fixed 7-day Header Strip (Пн–Вс always shown)
        WeekDaysHeaderGrid.Children.Clear();
        for (int d = 0; d < 7; d++)
        {
            DateOnly colDate = _viewingWeekMonday.AddDays(d);
            bool isToday = colDate == _today;

            var hdrBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(4, 5, 4, 5),
                Margin = new Thickness(2, 0, 2, 0),
                Background = isToday ? BrushRes("ActiveCardBgBrush") : Brushes.Transparent,
            };
            var hdrStack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            hdrStack.Children.Add(new TextBlock
            {
                Text = ScheduleDefaults.DayFulls[d],
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = isToday ? BrushRes("AccentBrush") : BrushRes("TextPrimaryBrush"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            });
            hdrStack.Children.Add(new TextBlock
            {
                Text = colDate.ToString("dd.MM", CultureInfo.InvariantCulture),
                FontSize = 10,
                Foreground = BrushRes("TextMutedBrush"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            });
            hdrBorder.Child = hdrStack;
            WeekDaysHeaderGrid.Children.Add(hdrBorder);
        }

        // Gather all blocks of the viewing week (classes + slot tasks)
        var classes = _db.GetAllClasses();
        var weekTasks = _db.GetSlotTasksForWeek(_viewingWeekMonday);
        string parity = CurrentViewingParity();

        var blocks = new List<TimelineBlockRef>();
        int earliestMin = 8 * 60;
        int latestMin = 22 * 60 + 30;

        for (int d = 0; d < 7; d++)
        {
            DateOnly cellDate = _viewingWeekMonday.AddDays(d);
            string cellIso = cellDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            foreach (var c in classes)
            {
                if (!RecurrenceService.ClassAppliesToDate(c, cellDate, parity)) continue;
                var (sMin, eMin) = RecurrenceService.GetEffectiveRange(c);
                earliestMin = Math.Min(earliestMin, sMin);
                latestMin = Math.Max(latestMin, eMin);
                blocks.Add(new TimelineBlockRef(true, c.Id, d, cellDate, sMin, eMin, c.Title, c, null));
            }

            foreach (var t in weekTasks)
            {
                if (t.DateIso != cellIso) continue;
                var (sMin, eMin) = RecurrenceService.GetEffectiveRange(t);
                earliestMin = Math.Min(earliestMin, sMin);
                latestMin = Math.Max(latestMin, eMin);
                blocks.Add(new TimelineBlockRef(false, t.Id, d, cellDate, sMin, eMin, t.Title, null, t));
            }
        }

        _gridStartMin = Math.Max(0, (earliestMin / 60) * 60);
        _gridEndMin = Math.Min(1440, Math.Max(22 * 60 + 30, ((latestMin + 59) / 60) * 60));
        _timelineBlocks = blocks;

        RenderWeekTimelineCanvas();
        if (WeekDaysCanvas.ActualWidth < 80)
        {
            Dispatcher.BeginInvoke(RenderWeekTimelineCanvas, DispatcherPriority.Loaded);
        }
    }

    private void WeekDaysCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && _activeTab == "week")
        {
            RenderWeekTimelineCanvas();
        }
    }

    private void RenderWeekTimelineCanvas()
    {
        double canvasWidth = WeekDaysCanvas.ActualWidth;
        if (canvasWidth < 60)
        {
            canvasWidth = 880;
        }

        double totalHeight = Math.Max(420, (_gridEndMin - _gridStartMin) * PixelsPerMinute + 14);
        WeekTimeRulerCanvas.Height = totalHeight;
        WeekDaysCanvas.Height = totalHeight;
        WeekTimeRulerCanvas.Children.Clear();
        WeekDaysCanvas.Children.Clear();

        double colWidth = canvasWidth / 7.0;
        var softLineBrush = BrushRes("BorderSoftBrush");
        var mutedBrush = BrushRes("TextMutedBrush");

        // Day background columns (subtle highlight for today + vertical dividers)
        for (int d = 0; d < 7; d++)
        {
            DateOnly colDate = _viewingWeekMonday.AddDays(d);
            double colLeft = d * colWidth;

            if (colDate == _today)
            {
                var todayBg = new Border
                {
                    Width = colWidth,
                    Height = totalHeight,
                    Background = BrushRes("AccentSoftBrush"),
                    Opacity = 0.28,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(todayBg, colLeft);
                Canvas.SetTop(todayBg, 0);
                WeekDaysCanvas.Children.Add(todayBg);
            }

            if (d > 0)
            {
                var vLine = new Line
                {
                    X1 = colLeft,
                    X2 = colLeft,
                    Y1 = 0,
                    Y2 = totalHeight,
                    Stroke = softLineBrush,
                    StrokeThickness = 1,
                    IsHitTestVisible = false,
                };
                WeekDaysCanvas.Children.Add(vLine);
            }
        }

        // Hour & half-hour horizontal lines + Time ruler labels
        int firstHour = (_gridStartMin / 60) * 60;
        for (int m = firstHour; m <= _gridEndMin; m += 30)
        {
            if (m < _gridStartMin) continue;
            double y = (m - _gridStartMin) * PixelsPerMinute;
            bool isFullHour = m % 60 == 0;

            var hLine = new Line
            {
                X1 = 0,
                X2 = canvasWidth,
                Y1 = y,
                Y2 = y,
                Stroke = softLineBrush,
                StrokeThickness = isFullHour ? 1 : 0.75,
                Opacity = isFullHour ? 0.9 : 0.45,
                IsHitTestVisible = false,
            };
            if (!isFullHour)
            {
                hLine.StrokeDashArray = new DoubleCollection { 4, 4 };
            }
            WeekDaysCanvas.Children.Add(hLine);

            if (isFullHour && m < _gridEndMin)
            {
                var lbl = new TextBlock
                {
                    Text = RecurrenceService.FormatMinutes(m),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = mutedBrush,
                };
                Canvas.SetLeft(lbl, 4);
                Canvas.SetTop(lbl, Math.Max(0, y - 7));
                WeekTimeRulerCanvas.Children.Add(lbl);
            }
        }

        // Render blocks per day using overlap clustering
        var classAttachCounts = _db.GetAttachmentCounts("class_item");
        var slotAttachCounts = _db.GetAttachmentCounts("slot_task");

        for (int d = 0; d < 7; d++)
        {
            var dayBlocks = _timelineBlocks
                .Where(b => b.DayIndex == d)
                .OrderBy(b => b.StartMin)
                .ThenBy(b => b.IsClass ? 0 : 1)
                .ToList();

            if (dayBlocks.Count == 0) continue;

            var placements = RecurrenceService.AssignOverlapColumns(
                dayBlocks.Select(b => (b.StartMin, b.EndMin)).ToList()
            );

            for (int i = 0; i < dayBlocks.Count; i++)
            {
                var block = dayBlocks[i];
                var pl = placements[i];
                double subColW = colWidth / pl.ColumnCount;
                double left = d * colWidth + pl.ColumnIndex * subColW + 3;
                double width = Math.Max(46, subColW - 6);
                double top = (block.StartMin - _gridStartMin) * PixelsPerMinute + 1;
                double height = Math.Max(42, (block.EndMin - block.StartMin) * PixelsPerMinute - 2);
                int attCount = block.IsClass
                    ? classAttachCounts.GetValueOrDefault(block.Id)
                    : slotAttachCounts.GetValueOrDefault(block.Id);

                var card = BuildTimelineBlockCard(block, left, top, width, height, attCount);
                Canvas.SetLeft(card, left);
                Canvas.SetTop(card, top);
                WeekDaysCanvas.Children.Add(card);
            }
        }

        // Current time marker line on today's column
        int todayOffset = _today.DayNumber - _viewingWeekMonday.DayNumber;
        if (todayOffset >= 0 && todayOffset < 7)
        {
            int nowMin = RecurrenceService.ToMinutes(TimeOnly.FromDateTime(DateTime.Now));
            if (nowMin >= _gridStartMin && nowMin <= _gridEndMin)
            {
                double nowY = (nowMin - _gridStartMin) * PixelsPerMinute;
                double x0 = todayOffset * colWidth;
                var nowLine = new Line
                {
                    X1 = x0 + 2,
                    X2 = x0 + colWidth - 2,
                    Y1 = nowY,
                    Y2 = nowY,
                    Stroke = BrushRes("AccentBrush"),
                    StrokeThickness = 2,
                    IsHitTestVisible = false,
                };
                var nowDot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = BrushRes("AccentBrush"),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(nowDot, x0 - 2);
                Canvas.SetTop(nowDot, nowY - 4);
                Canvas.SetZIndex(nowLine, 50);
                Canvas.SetZIndex(nowDot, 51);
                WeekDaysCanvas.Children.Add(nowLine);
                WeekDaysCanvas.Children.Add(nowDot);
            }
        }
    }

    private Border BuildTimelineBlockCard(TimelineBlockRef block, double left, double top, double width, double height, int attachCount)
    {
        bool isClass = block.IsClass;
        string sticker = isClass ? block.ClassItem!.Sticker : block.TaskItem!.Sticker;
        var (bg, fg) = isClass
            ? GetStickerBrushes(sticker)
            : (block.TaskItem!.IsUrgent && !block.TaskItem.IsDone
                ? (BrushRes("HighlightBgBrush"), BrushRes("HighlightTextBrush"))
                : GetStickerBrushes(sticker));

        bool isDone = !isClass && block.TaskItem!.IsDone;
        string timeText = RecurrenceService.FormatTimeRange(block.StartMin, block.EndMin);

        var card = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(7, 5, 7, 4),
            Background = bg,
            BorderBrush = _isEditMode
                ? BrushRes("AccentBrush")
                : (isClass ? BrushRes("ShellBorderBrush") : BrushRes("BorderSoftBrush")),
            BorderThickness = new Thickness(_isEditMode ? 1.5 : 1),
            Cursor = _isEditMode ? Cursors.SizeAll : Cursors.Hand,
            Opacity = isDone ? 0.56 : 1.0,
            ClipToBounds = true,
            ToolTip = isClass
                ? $"{block.Title}\n{timeText}" + (string.IsNullOrWhiteSpace(block.ClassItem!.Room) ? "" : $"\n{block.ClassItem.Room}")
                : $"{block.Title}\n{timeText}",
        };

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (_isEditMode)
        {
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(7) });
        }

        // Top row: Time Pill + Action Icons + File Attachment Badge
        var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };

        if (!isClass)
        {
            var capturedTask = block.TaskItem!;
            var delBtn = CreateDeleteIconButton(() =>
            {
                _db.DeleteSlotTask(capturedTask.Id);
                RenderAll();
            }, tooltip: "Удалить", compact: true);
            DockPanel.SetDock(delBtn, Dock.Right);
            topDock.Children.Add(delBtn);

            var urgBtn = CreateUrgentToggleButton(capturedTask.IsUrgent, () =>
            {
                _db.SetSlotTaskUrgent(capturedTask.Id, !capturedTask.IsUrgent);
                RenderAll();
            }, compact: true);
            DockPanel.SetDock(urgBtn, Dock.Right);
            topDock.Children.Add(urgBtn);
        }
        else if (_isEditMode)
        {
            var grip = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = fg,
                Opacity = 0.75,
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            };
            DockPanel.SetDock(grip, Dock.Right);
            topDock.Children.Add(grip);
        }

        string attachOwnerKind = isClass ? "class_item" : "slot_task";
        var attachBtn = CreateAttachmentBadgeButton(attachCount, fg, () => OpenFilesDialog(attachOwnerKind, block.Id, block.Title), compact: true);
        DockPanel.SetDock(attachBtn, Dock.Right);
        topDock.Children.Add(attachBtn);

        var timeBtn = new Button
        {
            Content = new TextBlock { Text = timeText, TextTrimming = TextTrimming.CharacterEllipsis },
            Style = (Style)FindResource("IconActionButton"),
            MinWidth = 44,
            Height = 21,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            Background = BrushRes("DockBgBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 0, 6, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Opacity = 0.95,
            ToolTip = "Нажмите, чтобы настроить точное время, дату и цвет",
        };
        timeBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            if (isClass) OpenEditClassDialog(block.ClassItem!);
            else OpenEditSlotTaskDialog(block.TaskItem!);
        };
        topDock.Children.Add(timeBtn);
        rootGrid.Children.Add(topDock);

        // Middle Content: Title + Optional Class Room / Teacher
        var bodyStack = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Top };
        var titleBlock = new TextBlock
        {
            Text = block.Title,
            FontSize = 11.5,
            FontWeight = isClass ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = fg,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextDecorations = isDone ? TextDecorations.Strikethrough : null,
        };
        bodyStack.Children.Add(titleBlock);

        if (isClass && height >= 56)
        {
            var cls = block.ClassItem!;
            var metaParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(cls.Room)) metaParts.Add(cls.Room);
            if (!string.IsNullOrWhiteSpace(cls.Teacher) && height >= 74) metaParts.Add(cls.Teacher);
            if (string.IsNullOrWhiteSpace(cls.ExactDateIso) && cls.ParityRule is "even" or "odd")
            {
                metaParts.Add(cls.ParityRule == "even" ? "чёт" : "нечёт");
            }
            string meta = string.Join(" · ", metaParts);
            if (!string.IsNullOrWhiteSpace(meta))
            {
                bodyStack.Children.Add(new TextBlock
                {
                    Text = meta,
                    FontSize = 9.5,
                    Foreground = fg,
                    Opacity = 0.85,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }
        }
        Grid.SetRow(bodyStack, 1);
        rootGrid.Children.Add(bodyStack);

        // Bottom resize grip in Edit Mode
        if (_isEditMode)
        {
            var resizeBar = new Border
            {
                Height = 7,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeNS,
                ToolTip = "Потяните, чтобы изменить длительность (:00 / :30)",
                Child = new Border
                {
                    Width = Math.Min(36, Math.Max(16, width * 0.35)),
                    Height = 2.5,
                    CornerRadius = new CornerRadius(1.2),
                    Background = fg,
                    Opacity = 0.45,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
                },
            };
            Grid.SetRow(resizeBar, 2);
            rootGrid.Children.Add(resizeBar);
        }

        card.Child = rootGrid;

        card.MouseLeftButtonDown += (_, ev) =>
        {
            ev.Handled = true;
            if (_isEditMode)
            {
                Point ptCanvas = ev.GetPosition(WeekDaysCanvas);
                Point ptCard = ev.GetPosition(card);
                bool isResize = height >= 28 && ptCard.Y >= height - 9;

                _dragSession = new DragSession
                {
                    Block = block,
                    IsResizing = isResize,
                    StartPoint = ptCanvas,
                    GrabOffsetY = ptCanvas.Y - top,
                    DurationMinutes = Math.Max(15, block.EndMin - block.StartMin),
                    SnappedDayIdx = block.DayIndex,
                    SnappedStartMin = block.StartMin,
                    SnappedEndMin = block.EndMin,
                };
                WeekDaysCanvas.CaptureMouse();
                return;
            }

            if (ev.ClickCount == 2)
            {
                if (isClass) OpenEditClassDialog(block.ClassItem!);
                else OpenEditSlotTaskDialog(block.TaskItem!);
            }
            else if (!isClass)
            {
                _db.SetSlotTaskDone(block.TaskItem!.Id, !block.TaskItem.IsDone);
                RenderAll();
            }
        };

        return card;
    }

    private void RenderTabBoards()
    {
        BtnBoardAll.Background = _boardFilter == "all" ? BrushRes("ActiveCardBgBrush") : BrushRes("CardBgBrush");
        BtnBoardStudy.Background = _boardFilter == "study" ? BrushRes("ActiveCardBgBrush") : BrushRes("CardBgBrush");
        BtnBoardWork.Background = _boardFilter == "work" ? BrushRes("ActiveCardBgBrush") : BrushRes("CardBgBrush");
        BtnBoardLife.Background = _boardFilter == "life" ? BrushRes("ActiveCardBgBrush") : BrushRes("CardBgBrush");

        BoardsWrapPanel.Children.Clear();
        var boards = _db.GetBoardsWithTasks()
            .Where(b => _boardFilter == "all" || b.GroupKind == _boardFilter)
            .ToList();
        var boardTaskAttachCounts = _db.GetAttachmentCounts("board_task");

        foreach (var board in boards)
        {
            BoardsWrapPanel.Children.Add(BuildBoardCard(board, boardTaskAttachCounts));
        }
    }

    private void RenderTabToday()
    {
        string weekIso = RecurrenceService.MondayOfWeek(_today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var focus = _db.GetWeekFocus(weekIso);
        int done = focus.Count(x => x.IsDone);
        int total = focus.Count;
        int pct = total > 0 ? (int)Math.Round(done * 100.0 / total) : 0;

        TxtTodayDialPct.Text = $"{pct}%";
        TxtTodayDialSub.Text = $"{done} из {total} дел";
        DrawRing(TodayDialCanvas, 156, 9, pct, drawKnob: true);

        var boards = _db.GetBoardsWithTasks();
        int urgentCount = focus.Count(x => x.IsUrgent && !x.IsDone)
            + boards.SelectMany(b => b.Items).Count(i => i.IsUrgent && !i.IsDone);
        TxtTodayUrgentCount.Text = urgentCount.ToString(CultureInfo.InvariantCulture);
        TxtTodayBoardsCount.Text = boards.Count.ToString(CultureInfo.InvariantCulture);

        string todayParity = TodayParity();
        TxtTodayChartParity.Text = todayParity == "even" ? "Чётная" : "Нечётная";

        // Compute weekly load per day
        var classes = _db.GetAllClasses();
        var weekMon = RecurrenceService.MondayOfWeek(_today);
        var slotTasks = _db.GetSlotTasksForWeek(weekMon);
        var classAttachCounts = _db.GetAttachmentCounts("class_item");
        var slotAttachCounts = _db.GetAttachmentCounts("slot_task");

        int[] dailyLoad = new int[7];
        for (int d = 0; d < 7; d++)
        {
            DateOnly dt = weekMon.AddDays(d);
            string dIso = dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int cCount = classes.Count(c => RecurrenceService.ClassAppliesToDate(c, dt, todayParity));
            int sCount = slotTasks.Count(t => t.DateIso == dIso);
            dailyLoad[d] = cCount + sCount;
        }
        DrawWeeklyChart(TodayChartCanvas, dailyLoad, RecurrenceService.ToMondayZeroWeekday(_today.DayOfWeek));

        // Right column: today entries sorted by exact start minute
        int wdIdx = RecurrenceService.ToMondayZeroWeekday(_today.DayOfWeek);
        TxtTodayRightTitle.Text = $"{ScheduleDefaults.DayFulls[wdIdx]}, {_today.ToString("d MMMM", RuCulture)}";
        TodaySlotsPanel.Children.Clear();

        var nowTime = TimeOnly.FromDateTime(DateTime.Now);
        int nowMin = RecurrenceService.ToMinutes(nowTime);
        var todayEntries = GetDayScheduleEntries(_today, todayParity);

        foreach (var entry in todayEntries)
        {
            bool isNow = nowMin >= entry.StartMin && nowMin < entry.EndMin;
            var card = new Border
            {
                Background = isNow ? BrushRes("ActiveCardBgBrush") : BrushRes("CardBgBrush"),
                BorderBrush = isNow ? BrushRes("AccentBrush") : BrushRes("ShellBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new TextBlock
            {
                Text = RecurrenceService.FormatTimeRange(entry.StartMin, entry.EndMin),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = isNow ? BrushRes("AccentBrush") : BrushRes("TextMutedBrush"),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            });

            var content = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Center };
            if (entry.ClassItem is not null)
            {
                var c = entry.ClassItem;
                var (bg, fg) = GetStickerBrushes(c.Sticker);
                var labelParts = new List<string> { c.Title };
                if (!string.IsNullOrWhiteSpace(c.Room)) labelParts.Add(c.Room);
                if (!string.IsNullOrWhiteSpace(c.Teacher)) labelParts.Add(c.Teacher);

                var clsDock = new DockPanel();
                var clsAttBtn = CreateAttachmentBadgeButton(
                    classAttachCounts.GetValueOrDefault(c.Id),
                    fg,
                    () => OpenFilesDialog("class_item", c.Id, c.Title),
                    compact: false
                );
                DockPanel.SetDock(clsAttBtn, Dock.Right);
                clsDock.Children.Add(clsAttBtn);
                clsDock.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", labelParts),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = fg,
                    TextWrapping = TextWrapping.Wrap,
                });

                content.Children.Add(new Border
                {
                    Background = bg,
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 4, 8, 4),
                    Child = clsDock,
                });
            }
            else if (entry.TaskItem is not null)
            {
                content.Children.Add(BuildSlotTaskChip(entry.TaskItem, slotAttachCounts.GetValueOrDefault(entry.TaskItem.Id)));
            }
            Grid.SetColumn(content, 1);
            grid.Children.Add(content);

            if (isNow)
            {
                var badge = new Border
                {
                    Background = BrushRes("AccentSoftBrush"),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = System.Windows.VerticalAlignment.Center,
                    Child = new TextBlock { Text = "Сейчас", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = BrushRes("AccentBrush") },
                };
                Grid.SetColumn(badge, 2);
                grid.Children.Add(badge);
            }

            card.Child = grid;
            TodaySlotsPanel.Children.Add(card);
        }

        if (todayEntries.Count == 0)
        {
            TodaySlotsPanel.Children.Add(new TextBlock
            {
                Text = "На сегодня пар и запланированных блоков нет",
                FontSize = 12,
                Foreground = BrushRes("TextMutedBrush"),
                Margin = new Thickness(4, 8, 0, 0),
            });
        }
    }

    // =========================================================================
    // UI COMPONENT BUILDERS
    // =========================================================================
    private Button CreateAttachmentBadgeButton(int count, Brush defaultForeground, Action onClick, bool compact = false)
    {
        bool hasFiles = count > 0;
        var btn = new Button
        {
            Style = (Style)FindResource("IconActionButton"),
            Content = hasFiles ? $"📎 {count}" : "📎",
            MinWidth = compact ? (hasFiles ? 34 : 23) : (hasFiles ? 42 : 28),
            Height = compact ? 21 : 26,
            Padding = compact
                ? (hasFiles ? new Thickness(5, 0, 5, 0) : new Thickness(3, 0, 3, 0))
                : (hasFiles ? new Thickness(7, 0, 7, 0) : new Thickness(4, 0, 4, 0)),
            FontSize = compact ? 10.5 : 12.5,
            FontWeight = hasFiles ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = hasFiles ? BrushRes("AccentBrush") : defaultForeground,
            Background = hasFiles ? BrushRes("AccentSoftBrush") : BrushRes("CardHoverBrush"),
            BorderBrush = hasFiles ? BrushRes("AccentBrush") : BrushRes("BorderSoftBrush"),
            Margin = compact ? new Thickness(3, 0, 0, 0) : new Thickness(4, 0, 0, 0),
            Opacity = hasFiles ? 1.0 : 0.95,
            ToolTip = hasFiles ? $"Прикреплено файлов: {count} (нажмите, чтобы открыть)" : "Прикрепить файлы",
        };
        btn.Click += (_, ev) =>
        {
            ev.Handled = true;
            onClick();
        };
        return btn;
    }

    private Button CreateUrgentToggleButton(bool isUrgent, Action onClick, bool compact = false)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("IconActionButton"),
            Content = "★",
            MinWidth = compact ? 23 : 28,
            Height = compact ? 21 : 26,
            Padding = new Thickness(0),
            FontSize = compact ? 11.5 : 13.5,
            Background = isUrgent ? BrushRes("HighlightBgBrush") : BrushRes("CardHoverBrush"),
            Foreground = isUrgent ? BrushRes("HighlightTextBrush") : BrushRes("TextPrimaryBrush"),
            BorderBrush = isUrgent ? BrushRes("HighlightTextBrush") : BrushRes("BorderSoftBrush"),
            Margin = compact ? new Thickness(3, 0, 0, 0) : new Thickness(4, 0, 0, 0),
            Opacity = isUrgent ? 1.0 : 0.88,
            ToolTip = isUrgent ? "Снять жёлтое выделение" : "Выделить как срочное (жёлтым)",
        };
        btn.Click += (_, ev) =>
        {
            ev.Handled = true;
            onClick();
        };
        return btn;
    }

    private Button CreateDeleteIconButton(Action onClick, string tooltip = "Удалить", bool compact = false)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("IconActionButton"),
            Content = "✕",
            MinWidth = compact ? 23 : 28,
            Height = compact ? 21 : 26,
            Padding = new Thickness(0),
            FontSize = compact ? 10.5 : 12.5,
            FontWeight = FontWeights.Bold,
            Background = BrushRes("CardHoverBrush"),
            Foreground = BrushRes("TextPrimaryBrush"),
            Margin = compact ? new Thickness(3, 0, 0, 0) : new Thickness(4, 0, 0, 0),
            Opacity = 0.88,
            ToolTip = tooltip,
        };
        btn.Click += (_, ev) =>
        {
            ev.Handled = true;
            onClick();
        };
        return btn;
    }

    private void OpenFilesDialog(string ownerKind, long ownerId, string title)
    {
        var dlg = new TaskFilesDialog(_db, ownerKind, ownerId, title) { Owner = this };
        dlg.ShowDialog();
        if (dlg.HasChanges)
        {
            RenderAll();
        }
    }

    private UIElement BuildWeekFocusRow(WeekFocusItem item, bool compact, int attachCount)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, compact ? 7 : 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var checkBtn = new Button
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(0, 1, 8, 0),
            Cursor = Cursors.Hand,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Background = item.IsDone ? BrushRes("AccentBrush") : Brushes.Transparent,
            BorderBrush = BrushRes("AccentBrush"),
            BorderThickness = new Thickness(1.6),
            Content = item.IsDone ? new TextBlock { Text = "✓", FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center } : null,
            Template = CreateCircleButtonTemplate(20),
        };
        checkBtn.Click += (_, _) =>
        {
            _db.SetWeekFocusDone(item.Id, !item.IsDone);
            RenderAll();
        };
        row.Children.Add(checkBtn);

        var titleText = new TextBlock
        {
            Text = item.Title,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = item.IsUrgent && !item.IsDone ? BrushRes("HighlightTextBrush") : BrushRes("TextPrimaryBrush"),
            Opacity = item.IsDone ? 0.45 : 1.0,
            TextDecorations = item.IsDone ? TextDecorations.Strikethrough : null,
        };
        var titleHolder = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = item.IsUrgent && !item.IsDone ? new Thickness(6, 1, 6, 1) : new Thickness(0),
            Background = item.IsUrgent && !item.IsDone ? BrushRes("HighlightBgBrush") : Brushes.Transparent,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Child = titleText,
        };
        titleHolder.MouseLeftButtonUp += (_, _) =>
        {
            _db.SetWeekFocusDone(item.Id, !item.IsDone);
            RenderAll();
        };
        Grid.SetColumn(titleHolder, 1);
        row.Children.Add(titleHolder);

        if (!compact)
        {
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            };
            var fileBtn = CreateAttachmentBadgeButton(attachCount, BrushRes("TextPrimaryBrush"), () => OpenFilesDialog("week_focus", item.Id, item.Title), compact: false);
            var urgBtn = CreateUrgentToggleButton(item.IsUrgent, () =>
            {
                _db.SetWeekFocusUrgent(item.Id, !item.IsUrgent);
                RenderAll();
            }, compact: false);
            var delBtn = CreateDeleteIconButton(() =>
            {
                _db.DeleteWeekFocus(item.Id);
                RenderAll();
            }, tooltip: "Удалить", compact: false);

            actions.Children.Add(fileBtn);
            actions.Children.Add(urgBtn);
            actions.Children.Add(delBtn);
            Grid.SetColumn(actions, 2);
            row.Children.Add(actions);
        }
        else if (attachCount > 0)
        {
            var fileBadge = CreateAttachmentBadgeButton(attachCount, BrushRes("TextPrimaryBrush"), () => OpenFilesDialog("week_focus", item.Id, item.Title), compact: true);
            Grid.SetColumn(fileBadge, 2);
            row.Children.Add(fileBadge);
        }

        return row;
    }

    private UIElement BuildSlotTaskChip(SlotTask st, int attachCount)
    {
        var (sMin, eMin) = RecurrenceService.GetEffectiveRange(st);
        var (defS, defE) = RecurrenceService.GetSlotDefaultMinutes(st.SlotIndex);

        var chip = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 3),
            Background = st.IsUrgent && !st.IsDone ? BrushRes("HighlightBgBrush") : BrushRes("ActiveCardBgBrush"),
            BorderBrush = BrushRes("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            ToolTip = $"{st.Title} ({RecurrenceService.FormatTimeRange(sMin, eMin)})",
        };
        var dock = new DockPanel();
        var del = CreateDeleteIconButton(() =>
        {
            _db.DeleteSlotTask(st.Id);
            RenderAll();
        }, tooltip: "Удалить", compact: false);
        DockPanel.SetDock(del, Dock.Right);
        dock.Children.Add(del);

        var urg = CreateUrgentToggleButton(st.IsUrgent, () =>
        {
            _db.SetSlotTaskUrgent(st.Id, !st.IsUrgent);
            RenderAll();
        }, compact: false);
        DockPanel.SetDock(urg, Dock.Right);
        dock.Children.Add(urg);

        var fileBtn = CreateAttachmentBadgeButton(attachCount, BrushRes("TextPrimaryBrush"), () => OpenFilesDialog("slot_task", st.Id, st.Title), compact: false);
        DockPanel.SetDock(fileBtn, Dock.Right);
        dock.Children.Add(fileBtn);

        var editMoveBtn = new Button
        {
            Style = (Style)FindResource("IconActionButton"),
            Content = "⇄",
            MinWidth = 28,
            Height = 26,
            Padding = new Thickness(0),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushRes("AccentBrush"),
            Background = BrushRes("AccentSoftBrush"),
            BorderBrush = BrushRes("AccentBrush"),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "Переместить или настроить минуты",
        };
        editMoveBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            OpenEditSlotTaskDialog(st);
        };
        DockPanel.SetDock(editMoveBtn, Dock.Right);
        dock.Children.Add(editMoveBtn);

        var textStack = new StackPanel();
        if (st.StartMinutes.HasValue || sMin != defS || eMin != defE)
        {
            textStack.Children.Add(new TextBlock
            {
                Text = RecurrenceService.FormatTimeRange(sMin, eMin),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushRes("AccentBrush"),
                Margin = new Thickness(0, 0, 0, 1),
            });
        }

        var txt = new TextBlock
        {
            Text = st.Title,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = st.IsUrgent && !st.IsDone ? BrushRes("HighlightTextBrush") : BrushRes("TextPrimaryBrush"),
            Opacity = st.IsDone ? 0.45 : 1.0,
            TextDecorations = st.IsDone ? TextDecorations.Strikethrough : null,
            TextWrapping = TextWrapping.Wrap,
            Cursor = Cursors.Hand,
        };
        textStack.Children.Add(txt);
        textStack.MouseLeftButtonUp += (_, _) =>
        {
            _db.SetSlotTaskDone(st.Id, !st.IsDone);
            RenderAll();
        };
        dock.Children.Add(textStack);

        chip.Child = dock;
        return chip;
    }

    private UIElement BuildBoardCard(Board board, Dictionary<long, int> boardTaskAttachCounts)
    {
        var (stBg, stFg) = GetStickerBrushes(board.Sticker);
        var card = new Border
        {
            Background = BrushRes("CardBgBrush"),
            BorderBrush = BrushRes("ShellBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 12, 12),
        };

        var root = new StackPanel();

        // Pastel Sticker Header with Task Counter & Two-Step Board Delete
        var hdr = new Border
        {
            Background = stBg,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 10),
        };
        var hdrDock = new DockPanel();
        bool isDeleteArmed = _armedDeleteBoardId == board.Id;

        var delBoardBtn = new Button
        {
            Style = (Style)FindResource("IconActionButton"),
            Content = isDeleteArmed ? "Удалить?" : "✕",
            MinWidth = isDeleteArmed ? 72 : 28,
            Height = 26,
            FontSize = isDeleteArmed ? 11.5 : 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = isDeleteArmed ? Brushes.White : stFg,
            Background = isDeleteArmed ? new SolidColorBrush(Color.FromRgb(225, 29, 72)) : BrushRes("CardHoverBrush"),
            BorderThickness = new Thickness(0),
            Padding = isDeleteArmed ? new Thickness(9, 0, 9, 0) : new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            Opacity = isDeleteArmed ? 1.0 : 0.92,
            ToolTip = isDeleteArmed ? "Нажмите ещё раз, чтобы удалить доску и все её задачи" : "Удалить доску",
        };
        delBoardBtn.Click += (_, _) =>
        {
            if (_armedDeleteBoardId != board.Id)
            {
                _armedDeleteBoardId = board.Id;
                RenderTabBoards();
                return;
            }
            _armedDeleteBoardId = null;
            _db.DeleteBoard(board.Id);
            ShowToast($"Доска «{board.Title}» удалена");
            RenderAll();
        };
        DockPanel.SetDock(delBoardBtn, Dock.Right);
        hdrDock.Children.Add(delBoardBtn);

        var countText = new TextBlock
        {
            Text = board.Items.Count(i => !i.IsDone).ToString(CultureInfo.InvariantCulture),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = stFg,
            Opacity = 0.78,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
        };
        DockPanel.SetDock(countText, Dock.Right);
        hdrDock.Children.Add(countText);

        hdrDock.Children.Add(new TextBlock
        {
            Text = board.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = stFg,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        hdr.Child = hdrDock;
        root.Children.Add(hdr);

        // Task list
        foreach (var item in board.Items)
        {
            var itemRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            itemRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            itemRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string fullLabel = string.IsNullOrWhiteSpace(item.DueLabel)
                ? item.Title
                : $"{item.Title} ({item.DueLabel})";

            var titleHolder = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = item.IsUrgent && !item.IsDone ? new Thickness(5, 1, 5, 1) : new Thickness(0),
                Margin = new Thickness(0, 0, 6, 0),
                Background = item.IsUrgent && !item.IsDone ? BrushRes("HighlightBgBrush") : Brushes.Transparent,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = fullLabel,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = item.IsUrgent && !item.IsDone ? BrushRes("HighlightTextBrush") : BrushRes("TextPrimaryBrush"),
                    Opacity = item.IsDone ? 0.45 : 1.0,
                    TextDecorations = item.IsDone ? TextDecorations.Strikethrough : null,
                },
            };
            titleHolder.MouseLeftButtonUp += (_, _) =>
            {
                _db.SetBoardTaskDone(item.Id, !item.IsDone);
                RenderAll();
            };
            itemRow.Children.Add(titleHolder);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = System.Windows.VerticalAlignment.Center };
            var fileBtn = CreateAttachmentBadgeButton(
                boardTaskAttachCounts.GetValueOrDefault(item.Id),
                BrushRes("TextPrimaryBrush"),
                () => OpenFilesDialog("board_task", item.Id, item.Title),
                compact: false
            );
            var urgBtn = CreateUrgentToggleButton(item.IsUrgent, () =>
            {
                _db.SetBoardTaskUrgent(item.Id, !item.IsUrgent);
                RenderAll();
            }, compact: false);

            var pushBtn = new Button
            {
                Style = (Style)FindResource("IconActionButton"),
                Content = "→нед",
                MinWidth = 50,
                Height = 26,
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushRes("AccentBrush"),
                Background = BrushRes("AccentSoftBrush"),
                BorderBrush = BrushRes("AccentBrush"),
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "Отправить в Фокус недели",
            };
            pushBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                string wIso = _viewingWeekMonday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var createdFocus = _db.AddWeekFocus(wIso, $"{board.Title}: {item.Title}", item.IsUrgent);
                _db.CopyAttachments("board_task", item.Id, "week_focus", createdFocus.Id);
                _activeTab = "week";
                RenderAll();
            };

            var delBtn = CreateDeleteIconButton(() =>
            {
                _db.DeleteBoardTask(item.Id);
                RenderAll();
            }, tooltip: "Удалить", compact: false);

            btns.Children.Add(fileBtn);
            btns.Children.Add(urgBtn);
            btns.Children.Add(pushBtn);
            btns.Children.Add(delBtn);
            Grid.SetColumn(btns, 1);
            itemRow.Children.Add(btns);

            root.Children.Add(itemRow);
        }

        // Inline Quick Add to Board
        var addBox = new TextBox
        {
            Style = (Style)FindResource("GlassInputBox"),
            Margin = new Thickness(0, 6, 0, 0),
            ToolTip = "Введите задачу и нажмите Enter",
            Tag = board.Id,
        };
        addBox.KeyDown += (s, ev) =>
        {
            if (ev.Key == Key.Enter && s is TextBox tb && !string.IsNullOrWhiteSpace(tb.Text))
            {
                _db.AddBoardTask(board.Id, tb.Text.Trim());
                tb.Text = string.Empty;
                RenderAll();
            }
        };
        root.Children.Add(addBox);

        card.Child = root;
        return card;
    }

    // =========================================================================
    // VECTOR CANVAS HELPERS (Ring Dial + Smooth Bezier Area Chart)
    // =========================================================================
    private void DrawRing(Canvas canvas, double size, double stroke, int percent, bool drawKnob)
    {
        canvas.Children.Clear();
        double cx = size / 2.0;
        double cy = size / 2.0;
        double r = (size - stroke * 2) / 2.0;

        var bgRing = new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Stroke = BrushRes("BorderSoftBrush"),
            StrokeThickness = stroke,
        };
        Canvas.SetLeft(bgRing, cx - r);
        Canvas.SetTop(bgRing, cy - r);
        canvas.Children.Add(bgRing);

        double clamped = Math.Clamp(percent, 0, 100);
        if (clamped <= 0) return;

        if (clamped >= 99.9)
        {
            var fullRing = new Ellipse
            {
                Width = r * 2,
                Height = r * 2,
                Stroke = BrushRes("PurpleGradBrush"),
                StrokeThickness = stroke,
            };
            Canvas.SetLeft(fullRing, cx - r);
            Canvas.SetTop(fullRing, cy - r);
            canvas.Children.Add(fullRing);
        }
        else
        {
            double startRad = -Math.PI / 2.0;
            double sweepRad = clamped / 100.0 * Math.PI * 2.0;
            double endRad = startRad + sweepRad;

            var startPt = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
            var endPt = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));

            var fig = new PathFigure { StartPoint = startPt };
            fig.Segments.Add(new ArcSegment
            {
                Point = endPt,
                Size = new Size(r, r),
                IsLargeArc = clamped > 50,
                SweepDirection = SweepDirection.Clockwise,
            });
            var geo = new PathGeometry();
            geo.Figures.Add(fig);

            var arc = new Path
            {
                Data = geo,
                Stroke = BrushRes("PurpleGradBrush"),
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };
            canvas.Children.Add(arc);

            if (drawKnob)
            {
                var knob = new Ellipse
                {
                    Width = 13,
                    Height = 13,
                    Fill = Brushes.White,
                    Stroke = BrushRes("AccentBrush"),
                    StrokeThickness = 2.8,
                };
                Canvas.SetLeft(knob, endPt.X - 6.5);
                Canvas.SetTop(knob, endPt.Y - 6.5);
                canvas.Children.Add(knob);
            }
        }
    }

    private void DrawWeeklyChart(Canvas canvas, int[] values, int highlightIndex)
    {
        canvas.Children.Clear();
        double w = canvas.ActualWidth > 40 ? canvas.ActualWidth : 340;
        double h = canvas.Height > 40 ? canvas.Height : 118;
        int maxVal = Math.Max(4, values.Max() + 1);

        var pts = new Point[7];
        for (int i = 0; i < 7; i++)
        {
            double x = 14 + i * (w - 28) / 6.0;
            double y = h - 14 - (values[i] / (double)maxVal) * (h - 28);
            pts[i] = new Point(x, y);
        }

        // Smooth cubic/bezier path
        var lineFig = new PathFigure { StartPoint = pts[0] };
        var areaFig = new PathFigure { StartPoint = new Point(pts[0].X, h - 8) };
        areaFig.Segments.Add(new LineSegment(pts[0], false));

        for (int i = 0; i < 6; i++)
        {
            double midX = (pts[i].X + pts[i + 1].X) / 2.0;
            var c1 = new Point(midX, pts[i].Y);
            var c2 = new Point(midX, pts[i + 1].Y);
            lineFig.Segments.Add(new BezierSegment(c1, c2, pts[i + 1], true));
            areaFig.Segments.Add(new BezierSegment(c1, c2, pts[i + 1], true));
        }
        areaFig.Segments.Add(new LineSegment(new Point(pts[6].X, h - 8), false));
        areaFig.IsClosed = true;

        var areaGeo = new PathGeometry();
        areaGeo.Figures.Add(areaFig);
        var areaBrush = new LinearGradientBrush(
            Color.FromArgb(88, 124, 92, 250),
            Color.FromArgb(0, 124, 92, 250),
            new Point(0, 0),
            new Point(0, 1)
        );
        canvas.Children.Add(new Path { Data = areaGeo, Fill = areaBrush });

        var lineGeo = new PathGeometry();
        lineGeo.Figures.Add(lineFig);
        canvas.Children.Add(new Path
        {
            Data = lineGeo,
            Stroke = BrushRes("AccentBrush"),
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
        });

        Point hl = pts[Math.Clamp(highlightIndex, 0, 6)];
        var dot = new Ellipse
        {
            Width = 11,
            Height = 11,
            Fill = Brushes.White,
            Stroke = BrushRes("AccentBrush"),
            StrokeThickness = 2.5,
        };
        Canvas.SetLeft(dot, hl.X - 5.5);
        Canvas.SetTop(dot, hl.Y - 5.5);
        canvas.Children.Add(dot);
    }

    private Brush BrushRes(string key) => (Brush)FindResource(key);

    private (Brush Bg, Brush Fg) GetStickerBrushes(string sticker) => sticker switch
    {
        "mint" => (BrushRes("StickerMintBg"), BrushRes("StickerMintFg")),
        "butter" => (BrushRes("StickerButterBg"), BrushRes("StickerButterFg")),
        "sky" => (BrushRes("StickerSkyBg"), BrushRes("StickerSkyFg")),
        "orchid" => (BrushRes("StickerOrchidBg"), BrushRes("StickerOrchidFg")),
        "coral" => (BrushRes("StickerCoralBg"), BrushRes("StickerCoralFg")),
        _ => (BrushRes("StickerLavenderBg"), BrushRes("StickerLavenderFg")),
    };

    private static ControlTemplate CreateCircleButtonTemplate(double size)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        borderFactory.AppendChild(cp);

        template.VisualTree = borderFactory;
        return template;
    }

    // =========================================================================
    // EDIT MODE (DRAG & DROP) & BLOCK EDITOR HANDLERS
    // =========================================================================
    private void ShowToast(string message, bool isSuccess = true, bool sticky = false, bool showCancelEdit = false)
    {
        ToastBanner.Visibility = Visibility.Visible;
        TxtToastMessage.Text = message;
        ToastLed.Fill = isSuccess
            ? new SolidColorBrush(Color.FromRgb(124, 92, 250))
            : new SolidColorBrush(Color.FromRgb(225, 29, 72));
        BtnToastCancelEdit.Visibility = showCancelEdit ? Visibility.Visible : Visibility.Collapsed;

        _toastAutoHideTimer.Stop();
        if (!sticky)
        {
            _toastAutoHideTimer.Start();
        }
    }

    private void ToggleEditMode_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode)
        {
            CancelEditMode();
            return;
        }

        _isEditMode = true;
        _dragSession = null;
        ShowToast("Режим редактирования: перетаскивайте блоки (:00 / :30) или тяните за низ для длительности", isSuccess: true, sticky: true, showCancelEdit: true);
        RenderAll();
    }

    private void CancelEditMode_Click(object sender, RoutedEventArgs e) => CancelEditMode();

    private void CloseToast_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode)
        {
            CancelEditMode();
        }
        else
        {
            _toastAutoHideTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelEditMode()
    {
        _isEditMode = false;
        ClearActiveDrag();
        _toastAutoHideTimer.Stop();
        ToastBanner.Visibility = Visibility.Collapsed;
        RenderAll();
    }

    private void ClearActiveDrag()
    {
        if (_dragSession?.GhostBorder is not null)
        {
            WeekDaysCanvas.Children.Remove(_dragSession.GhostBorder);
        }
        _dragSession = null;
        if (WeekDaysCanvas.IsMouseCaptured)
        {
            WeekDaysCanvas.ReleaseMouseCapture();
        }
    }

    private void WeekDaysCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isEditMode || _dragSession is not null) return;

        double canvasWidth = WeekDaysCanvas.ActualWidth;
        if (canvasWidth < 60) return;

        Point pt = e.GetPosition(WeekDaysCanvas);
        double colWidth = canvasWidth / 7.0;
        int dayIdx = Math.Clamp((int)(pt.X / colWidth), 0, 6);
        int rawMin = _gridStartMin + (int)Math.Round(pt.Y / PixelsPerMinute);
        int flooredHalfHour = Math.Clamp((rawMin / 30) * 30, 0, 23 * 60);

        OpenAddDialog(AddDialogMode.Slot, dayIdx, RecurrenceService.MapTimeToSlotIndex(flooredHalfHour), flooredHalfHour, 60);
    }

    private void WeekDaysCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSession is null) return;

        double canvasWidth = WeekDaysCanvas.ActualWidth;
        if (canvasWidth < 60) return;

        Point pt = e.GetPosition(WeekDaysCanvas);
        if (!_dragSession.HasMoved)
        {
            if (Math.Abs(pt.X - _dragSession.StartPoint.X) < 5 && Math.Abs(pt.Y - _dragSession.StartPoint.Y) < 5)
            {
                return;
            }
            _dragSession.HasMoved = true;

            var ghostLabel = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
            };
            var ghostBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8, 5, 8, 5),
                Background = new SolidColorBrush(Color.FromArgb(205, 124, 92, 250)),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                IsHitTestVisible = false,
                Child = ghostLabel,
            };
            Canvas.SetZIndex(ghostBorder, 999);
            _dragSession.GhostLabel = ghostLabel;
            _dragSession.GhostBorder = ghostBorder;
            WeekDaysCanvas.Children.Add(ghostBorder);
        }

        double colWidth = canvasWidth / 7.0;
        if (_dragSession.IsResizing)
        {
            int rawEnd = _gridStartMin + (int)Math.Round(pt.Y / PixelsPerMinute);
            int snappedEnd = RecurrenceService.SnapToHalfHour(rawEnd, _dragSession.Block.StartMin + 30, 23 * 60 + 59);
            if (snappedEnd <= _dragSession.Block.StartMin)
            {
                snappedEnd = Math.Min(1439, _dragSession.Block.StartMin + 30);
            }
            _dragSession.SnappedDayIdx = _dragSession.Block.DayIndex;
            _dragSession.SnappedStartMin = _dragSession.Block.StartMin;
            _dragSession.SnappedEndMin = snappedEnd;
        }
        else
        {
            int targetDay = Math.Clamp((int)(pt.X / colWidth), 0, 6);
            int rawStart = _gridStartMin + (int)Math.Round((pt.Y - _dragSession.GrabOffsetY) / PixelsPerMinute);
            int maxStart = Math.Max(0, 23 * 60 + 30 - _dragSession.DurationMinutes);
            int snappedStart = RecurrenceService.SnapToHalfHour(rawStart, 0, Math.Max(0, Math.Min(23 * 60 + 30, maxStart)));
            int snappedEnd = Math.Clamp(snappedStart + _dragSession.DurationMinutes, snappedStart + 15, 1439);

            _dragSession.SnappedDayIdx = targetDay;
            _dragSession.SnappedStartMin = snappedStart;
            _dragSession.SnappedEndMin = snappedEnd;
        }

        if (_dragSession.GhostBorder is not null && _dragSession.GhostLabel is not null)
        {
            double left = _dragSession.SnappedDayIdx * colWidth + 3;
            double top = Math.Max(0, (_dragSession.SnappedStartMin - _gridStartMin) * PixelsPerMinute + 1);
            double height = Math.Max(34, (_dragSession.SnappedEndMin - _dragSession.SnappedStartMin) * PixelsPerMinute - 2);
            DateOnly targetDate = _viewingWeekMonday.AddDays(_dragSession.SnappedDayIdx);

            _dragSession.GhostBorder.Width = Math.Max(46, colWidth - 6);
            _dragSession.GhostBorder.Height = height;
            Canvas.SetLeft(_dragSession.GhostBorder, left);
            Canvas.SetTop(_dragSession.GhostBorder, top);

            _dragSession.GhostLabel.Text = $"{ScheduleDefaults.DayShorts[_dragSession.SnappedDayIdx]} {targetDate:dd.MM} · {RecurrenceService.FormatTimeRange(_dragSession.SnappedStartMin, _dragSession.SnappedEndMin)}\n{_dragSession.Block.Title}";
        }
    }

    private void WeekDaysCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragSession is null) return;

        var session = _dragSession;
        ClearActiveDrag();

        if (!session.HasMoved)
        {
            if (session.Block.IsClass) OpenEditClassDialog(session.Block.ClassItem!);
            else OpenEditSlotTaskDialog(session.Block.TaskItem!);
            return;
        }

        DateOnly targetDate = _viewingWeekMonday.AddDays(session.SnappedDayIdx);
        string targetIso = targetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        int mappedSlot = RecurrenceService.MapTimeToSlotIndex(session.SnappedStartMin);
        string newTimeLabel = RecurrenceService.FormatTimeRange(session.SnappedStartMin, session.SnappedEndMin);

        if (session.Block.IsClass)
        {
            var cls = session.Block.ClassItem!;
            string? newExactIso = string.IsNullOrWhiteSpace(cls.ExactDateIso) ? null : targetIso;
            _db.MoveClassItem(cls.Id, session.SnappedDayIdx, mappedSlot, newExactIso, session.SnappedStartMin, session.SnappedEndMin, newTimeLabel);
        }
        else
        {
            _db.MoveSlotTask(session.Block.Id, targetIso, mappedSlot, session.SnappedStartMin, session.SnappedEndMin);
        }

        ShowToast(
            $"Перенесено «{session.Block.Title}» → {ScheduleDefaults.DayShorts[session.SnappedDayIdx]} {targetDate:dd.MM}, {newTimeLabel}",
            isSuccess: true,
            sticky: _isEditMode,
            showCancelEdit: _isEditMode
        );
        RenderAll();
    }

    private void WeekDaysCanvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragSession is not null)
        {
            ClearActiveDrag();
        }
    }

    private void OpenEditSlotTaskDialog(SlotTask task)
    {
        var dlg = new EditBlockDialog(_db, task) { Owner = this };
        if (dlg.ShowDialog() != true)
        {
            if (dlg.AttachmentsChanged) RenderAll();
            return;
        }

        if (dlg.ResultAction == EditBlockResultAction.Delete)
        {
            _db.DeleteSlotTask(task.Id);
            ShowToast($"Удалено «{task.Title}»", sticky: _isEditMode, showCancelEdit: _isEditMode);
            RenderAll();
            return;
        }

        task.Title = dlg.BlockTitle;
        task.DateIso = dlg.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        task.SlotIndex = dlg.MappedSlotIndex;
        task.StartMinutes = dlg.StartMinutes;
        task.EndMinutes = dlg.EndMinutes;
        task.IsUrgent = dlg.IsUrgent;
        task.Sticker = dlg.SelectedSticker;
        _db.UpdateSlotTask(task);

        _viewingWeekMonday = RecurrenceService.MondayOfWeek(dlg.SelectedDate);
        ShowToast(
            $"Сохранено: {task.Title} ({dlg.SelectedDate:dd.MM}, {RecurrenceService.FormatTimeRange(dlg.StartMinutes, dlg.EndMinutes)})",
            sticky: _isEditMode,
            showCancelEdit: _isEditMode
        );
        RenderAll();
    }

    private void OpenEditClassDialog(ClassScheduleItem cls)
    {
        var dlg = new EditBlockDialog(_db, cls, _viewingWeekMonday) { Owner = this };
        if (dlg.ShowDialog() != true)
        {
            if (dlg.AttachmentsChanged) RenderAll();
            return;
        }

        if (dlg.ResultAction == EditBlockResultAction.Delete)
        {
            _db.DeleteClassItem(cls.Id);
            ShowToast($"Удалено «{cls.Title}»", sticky: _isEditMode, showCancelEdit: _isEditMode);
            RenderAll();
            return;
        }

        cls.Title = dlg.BlockTitle;
        cls.Room = dlg.RoomText;
        cls.Teacher = dlg.TeacherText;
        cls.Sticker = dlg.SelectedSticker;
        cls.StartMinutes = dlg.StartMinutes;
        cls.EndMinutes = dlg.EndMinutes;
        cls.SlotIndex = dlg.MappedSlotIndex;
        cls.TimeLabel = RecurrenceService.FormatTimeRange(dlg.StartMinutes, dlg.EndMinutes);

        if (!string.IsNullOrWhiteSpace(cls.ExactDateIso))
        {
            cls.ExactDateIso = dlg.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            cls.DayOfWeek = RecurrenceService.ToMondayZeroWeekday(dlg.SelectedDate.DayOfWeek);
            _viewingWeekMonday = RecurrenceService.MondayOfWeek(dlg.SelectedDate);
        }
        else
        {
            cls.DayOfWeek = dlg.SelectedDayOfWeek;
            cls.ParityRule = dlg.SelectedParityRule;
        }

        _db.UpdateClassItem(cls);
        ShowToast(
            $"Сохранено: {cls.Title} ({cls.TimeLabel})",
            sticky: _isEditMode,
            showCancelEdit: _isEditMode
        );
        RenderAll();
    }

    // =========================================================================
    // UI EVENT HANDLERS
    // =========================================================================
    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            DesktopPinHelper.SendToDesktopBottom(this);
        }
    }

    private void CollapseToWidget_Click(object sender, RoutedEventArgs e) => ShowInMode("widget");

    private void WidgetOpenWeek_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "week";
        ShowInMode("full");
    }

    private void WidgetOpenToday_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "today";
        ShowInMode("full");
    }

    private void WidgetOpenBoards_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "boards";
        ShowInMode("full");
    }

    private void ToggleWidgetTodayList_Click(object sender, RoutedEventArgs e)
    {
        _widgetTodayExpanded = !_widgetTodayExpanded;
        RenderWidget();
    }

    private void TabBtnWeek_Click(object sender, RoutedEventArgs e) { _armedDeleteBoardId = null; _activeTab = "week"; RenderAll(); }
    private void TabBtnBoards_Click(object sender, RoutedEventArgs e) { _armedDeleteBoardId = null; _activeTab = "boards"; RenderAll(); }
    private void TabBtnToday_Click(object sender, RoutedEventArgs e) { _armedDeleteBoardId = null; _activeTab = "today"; RenderAll(); }

    private void PrevWeek_Click(object sender, RoutedEventArgs e) { _viewingWeekMonday = _viewingWeekMonday.AddDays(-7); RenderAll(); }
    private void NextWeek_Click(object sender, RoutedEventArgs e) { _viewingWeekMonday = _viewingWeekMonday.AddDays(7); RenderAll(); }

    private void GoThisWeek_Click(object sender, RoutedEventArgs e)
    {
        _today = DateOnly.FromDateTime(DateTime.Now);
        _viewingWeekMonday = RecurrenceService.MondayOfWeek(_today);
        if (_activeTab == "boards") _activeTab = "week";
        RenderAll();

        if (_activeTab == "week")
        {
            int nowMin = RecurrenceService.ToMinutes(TimeOnly.FromDateTime(DateTime.Now));
            double offsetY = Math.Max(0, (nowMin - _gridStartMin - 90) * PixelsPerMinute);
            Dispatcher.BeginInvoke(() => WeekTimelineScroll.ScrollToVerticalOffset(offsetY), DispatcherPriority.Loaded);
        }
    }

    private async void SyncTpu_Click(object sender, RoutedEventArgs e)
    {
        await SyncTpuScheduleAsync(_prefs.TpuScheduleUrl, interactive: true);
    }

    private void BoardFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag)
        {
            _armedDeleteBoardId = null;
            _boardFilter = tag;
            RenderTabBoards();
        }
    }

    private void TxtQuickWeekFocus_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddQuickWeekFocus_Click(sender, e);
    }

    private void AddQuickWeekFocus_Click(object sender, RoutedEventArgs e)
    {
        string text = TxtQuickWeekFocus.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;
        string weekIso = _viewingWeekMonday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _db.AddWeekFocus(weekIso, text);
        TxtQuickWeekFocus.Text = string.Empty;
        RenderAll();
    }

    private void OpenAddDialog_Click(object sender, RoutedEventArgs e) =>
        OpenAddDialog(AddDialogMode.Slot, RecurrenceService.ToMondayZeroWeekday(_today.DayOfWeek), 4);

    private void OpenAddBoard_Click(object sender, RoutedEventArgs e) =>
        OpenAddDialog(AddDialogMode.Board, 0, 4);

    private void OpenAddDialog(AddDialogMode mode, int dayOfWeek, int slotIndex, int? customStartMinutes = null, int durationMinutes = 60)
    {
        var dlg = new AddItemDialog(mode, dayOfWeek, slotIndex, customStartMinutes, durationMinutes) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        if (dlg.ResultMode == AddDialogMode.Slot)
        {
            string dIso = _viewingWeekMonday.AddDays(dlg.SelectedDayOfWeek).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var createdSlot = _db.AddSlotTask(dIso, dlg.SelectedSlotIndex, dlg.ItemTitle, dlg.SelectedSticker, dlg.IsUrgent, dlg.StartMinutes, dlg.EndMinutes);
            foreach (string path in dlg.PendingAttachmentPaths)
            {
                _db.AddAttachment("slot_task", createdSlot.Id, path);
            }
            _activeTab = "week";
        }
        else if (dlg.ResultMode == AddDialogMode.Pair)
        {
            bool isShift = dlg.SelectedParityRule == "shift";
            var createdClass = _db.AddClassItem(new ClassScheduleItem
            {
                DayOfWeek = dlg.SelectedDayOfWeek,
                SlotIndex = dlg.SelectedSlotIndex,
                Title = dlg.ItemTitle,
                Room = dlg.RoomText,
                Sticker = dlg.SelectedSticker,
                ParityRule = isShift ? "all" : dlg.SelectedParityRule,
                ShiftAnchorIso = isShift ? dlg.ShiftAnchorIso : null,
                ShiftWorkDays = dlg.ShiftWorkDays,
                ShiftOffDays = dlg.ShiftOffDays,
                IsEnabled = true,
                StartMinutes = dlg.StartMinutes,
                EndMinutes = dlg.EndMinutes,
                TimeLabel = RecurrenceService.FormatTimeRange(dlg.StartMinutes, dlg.EndMinutes),
            });
            foreach (string path in dlg.PendingAttachmentPaths)
            {
                _db.AddAttachment("class_item", createdClass.Id, path);
            }
            _activeTab = "week";
        }
        else
        {
            _db.CreateBoard(dlg.ItemTitle, dlg.SelectedBoardGroup, dlg.SelectedSticker);
            _activeTab = "boards";
        }

        RenderAll();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog(
            _prefs,
            CurrentViewingParity(),
            updated =>
            {
                string normalizedTheme = string.Equals(updated.Theme, "dark", StringComparison.OrdinalIgnoreCase)
                    ? "dark"
                    : "light";
                bool themeChanged = !string.Equals(App.CurrentTheme, normalizedTheme, StringComparison.OrdinalIgnoreCase);

                _prefs = new AppPrefs
                {
                    Theme = normalizedTheme,
                    GlassOpacity = updated.GlassOpacity,
                    ParityAnchorMondayIso = updated.ParityAnchorMondayIso,
                    ParityAnchorIsEven = updated.ParityAnchorIsEven,
                    ShowSunday = true,
                    WindowMode = updated.WindowMode,
                    WidgetLeft = updated.WidgetLeft,
                    WidgetTop = updated.WidgetTop,
                    AlwaysOnTop = false,
                    TpuScheduleUrl = updated.TpuScheduleUrl,
                    TpuLastSyncIso = updated.TpuLastSyncIso,
                    TpuSchoolId = updated.TpuSchoolId,
                    TpuSchoolName = updated.TpuSchoolName,
                    TpuGroupName = updated.TpuGroupName,
                };
                _db.SavePrefs(_prefs);
                if (themeChanged) App.ApplyTheme(_prefs.Theme);
                ApplyGlassOpacity();
                DesktopPinHelper.SendToDesktopBottom(this);
                RenderAll();
            },
            () =>
            {
                _prefs = _db.FlipParity();
                RenderAll();
            },
            () =>
            {
                _db.ClearAllUserData();
                RenderAll();
            },
            async (updatedPrefs, replaceAll) =>
            {
                _prefs.TpuScheduleUrl = updatedPrefs.TpuScheduleUrl;
                _prefs.TpuSchoolId = updatedPrefs.TpuSchoolId;
                _prefs.TpuSchoolName = updatedPrefs.TpuSchoolName;
                _prefs.TpuGroupName = updatedPrefs.TpuGroupName;
                _db.SavePrefs(_prefs);
                await SyncTpuScheduleAsync(updatedPrefs.TpuScheduleUrl, interactive: true, replaceAllTpu: replaceAll);
            },
            _db.GetSyncConfig(),
            async (serverUrl, username, password, isRegister) =>
            {
                if (isRegister)
                {
                    await _syncService.RegisterAsync(serverUrl, username, password);
                }
                else
                {
                    await _syncService.LoginAsync(serverUrl, username, password);
                }
                _isCloudSyncSignedIn = true;
                SyncResult res = await _syncService.SyncNowAsync();
                if (res.ChangedLocalData)
                {
                    RenderAll();
                }
                return _db.GetSyncConfig();
            },
            async serverUrl =>
            {
                SyncConfig cfg = _db.GetSyncConfig();
                string normalized = SyncService.NormalizeServerUrl(serverUrl);
                if (!string.Equals(cfg.ServerUrl, normalized, StringComparison.Ordinal))
                {
                    cfg.ServerUrl = normalized;
                    _db.SaveSyncConfig(cfg);
                }
                SyncResult res = await _syncService.SyncNowAsync();
                _isCloudSyncSignedIn = _db.GetSyncConfig().IsSignedIn;
                if (res.ChangedLocalData)
                {
                    RenderAll();
                }
                return res;
            },
            async () =>
            {
                await _syncService.LogoutAsync();
                _isCloudSyncSignedIn = false;
                _syncDebounceTimer.Stop();
            },
            serverUrl =>
            {
                SyncConfig cfg = _db.GetSyncConfig();
                cfg.ServerUrl = serverUrl;
                _db.SaveSyncConfig(cfg);
            }
        ) { Owner = this };

        if (dlg.ShowDialog() == true && dlg.NeedsTpuSyncAfterSave)
        {
            _ = SyncTpuScheduleAsync(_prefs.TpuScheduleUrl, interactive: true, replaceAllTpu: true);
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_dragSession is not null)
            {
                ClearActiveDrag();
            }
            else if (_isEditMode)
            {
                CancelEditMode();
            }
            else if (ToastBanner.Visibility == Visibility.Visible)
            {
                _toastAutoHideTimer.Stop();
                ToastBanner.Visibility = Visibility.Collapsed;
            }
            else if (_prefs.WindowMode == "full")
            {
                ShowInMode("widget");
            }
            return;
        }

        if (Keyboard.FocusedElement is TextBox) return;

        if (e.Key == Key.D1) { _activeTab = "week"; RenderAll(); }
        else if (e.Key == Key.D2) { _activeTab = "boards"; RenderAll(); }
        else if (e.Key == Key.D3) { _activeTab = "today"; RenderAll(); }
    }
}

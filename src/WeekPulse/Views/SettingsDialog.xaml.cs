using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Views;

public partial class SettingsDialog : Window
{
    private readonly AppPrefs _prefs;
    private readonly string _initialTpuUrl;
    private string? _syncedUrl;
    private readonly Action<AppPrefs> _onLiveUpdate;
    private readonly Action _onFlipParity;
    private readonly Action _onClearData;
    private readonly Func<AppPrefs, bool, Task> _onSyncTpu;
    private readonly Func<string, string, string, bool, Task<SyncConfig>>? _onAuthSync;
    private readonly Func<string, Task<SyncResult>>? _onSyncCloudNow;
    private readonly Func<Task>? _onLogoutSync;
    private readonly Action<string>? _onSaveSyncUrl;
    private SyncConfig _syncConfig;
    private bool _clearArmed;
    private readonly bool _initialized;
    private bool _isDraggingOpacity;

    private List<TpuSchool> _schools = [];
    private List<TpuGroupOption> _currentGroups = [];
    private int? _selectedCourseFilter;
    private bool _isLoadingGroups;

    public bool NeedsTpuSyncAfterSave { get; private set; }

    public SettingsDialog(
        AppPrefs prefs,
        string currentParity,
        Action<AppPrefs> onLiveUpdate,
        Action onFlipParity,
        Action onClearData,
        Func<AppPrefs, bool, Task> onSyncTpu,
        SyncConfig? syncConfig = null,
        Func<string, string, string, bool, Task<SyncConfig>>? onAuthSync = null,
        Func<string, Task<SyncResult>>? onSyncCloudNow = null,
        Func<Task>? onLogoutSync = null,
        Action<string>? onSaveSyncUrl = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DesktopPinHelper.ApplyToolWindowStyle(this);
        _prefs = ClonePrefs(prefs);
        _initialTpuUrl = _prefs.TpuScheduleUrl;
        _syncedUrl = _initialTpuUrl;
        _onLiveUpdate = onLiveUpdate;
        _onFlipParity = onFlipParity;
        _onClearData = onClearData;
        _onSyncTpu = onSyncTpu;
        _syncConfig = syncConfig ?? new SyncConfig();
        _onAuthSync = onAuthSync;
        _onSyncCloudNow = onSyncCloudNow;
        _onLogoutSync = onLogoutSync;
        _onSaveSyncUrl = onSaveSyncUrl;

        SliderOpacity.Value = Math.Clamp(_prefs.GlassOpacity, 0.74, 0.98);
        LblOpacity.Text = $"{Math.Round(SliderOpacity.Value * 100)}%";
        LblParityStatus.Text = $"Сейчас: {(currentParity == "even" ? "Чётная неделя" : "Нечётная неделя")}";

        RenderInitialTpuDisplay();
        RenderSyncState();
        SyncThemeButtons();
        _initialized = true;
        Loaded += OnDialogLoaded;
    }

    private static AppPrefs ClonePrefs(AppPrefs src) => new()
    {
        Theme = src.Theme,
        GlassOpacity = src.GlassOpacity,
        ParityAnchorMondayIso = src.ParityAnchorMondayIso,
        ParityAnchorIsEven = src.ParityAnchorIsEven,
        ShowSunday = true,
        WindowMode = src.WindowMode,
        WidgetLeft = src.WidgetLeft,
        WidgetTop = src.WidgetTop,
        AlwaysOnTop = false,
        TpuScheduleUrl = src.TpuScheduleUrl,
        TpuLastSyncIso = src.TpuLastSyncIso,
        TpuSchoolId = src.TpuSchoolId,
        TpuSchoolName = src.TpuSchoolName,
        TpuGroupName = src.TpuGroupName,
    };

    private void RenderInitialTpuDisplay()
    {
        TxtSelectedSchool.Text = !string.IsNullOrWhiteSpace(_prefs.TpuSchoolName)
            ? _prefs.TpuSchoolName
            : (string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl) ? "Выберите инженерную школу / подразделение" : "Определение школы…");

        TxtSelectedGroup.Text = !string.IsNullOrWhiteSpace(_prefs.TpuGroupName)
            ? _prefs.TpuGroupName
            : (string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl) ? "Сначала выберите школу" : "Определение группы…");

        LblTpuSyncStatus.Text = FormatSyncStatus(_prefs.TpuLastSyncIso);
    }

    private static string FormatSyncStatus(string iso)
    {
        if (string.IsNullOrWhiteSpace(iso))
        {
            return "Ещё не синхронизировалось";
        }
        if (DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
        {
            return $"Обновлено: {dto.ToLocalTime():dd.MM.yyyy HH:mm}";
        }
        return $"Обновлено: {iso}";
    }

    private async void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        await LoadCatalogOnOpenAsync();
    }

    private async Task LoadCatalogOnOpenAsync()
    {
        try
        {
            var schoolsTask = TpuScheduleService.FetchSchoolsAsync();
            Task<TpuGroupContext>? ctxTask = null;
            if (!_prefs.TpuSchoolId.HasValue && !string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl))
            {
                ctxTask = TpuScheduleService.ResolveGroupContextFromUrlAsync(_prefs.TpuScheduleUrl);
            }

            _schools = await schoolsTask;

            if (ctxTask is not null)
            {
                try
                {
                    var ctx = await ctxTask;
                    if (ctx.SchoolId.HasValue)
                    {
                        _prefs.TpuSchoolId = ctx.SchoolId;
                    }
                    if (!string.IsNullOrWhiteSpace(ctx.GroupName) && string.IsNullOrWhiteSpace(_prefs.TpuGroupName))
                    {
                        _prefs.TpuGroupName = ctx.GroupName;
                    }
                }
                catch
                {
                    // Context resolution is best-effort if old group URL is stale
                }
            }

            if (_prefs.TpuSchoolId.HasValue)
            {
                var matchedSchool = _schools.FirstOrDefault(s => s.Id == _prefs.TpuSchoolId.Value);
                if (matchedSchool is not null)
                {
                    _prefs.TpuSchoolName = matchedSchool.Name;
                }
            }

            TxtSelectedSchool.Text = !string.IsNullOrWhiteSpace(_prefs.TpuSchoolName)
                ? _prefs.TpuSchoolName
                : "Выберите инженерную школу / подразделение";

            RenderSchoolList();

            if (_prefs.TpuSchoolId.HasValue)
            {
                await LoadGroupsForSchoolAsync(_prefs.TpuSchoolId.Value, autoOpenPicker: false);
            }
            else if (string.IsNullOrWhiteSpace(_prefs.TpuGroupName))
            {
                TxtSelectedGroup.Text = "Выберите школу выше";
            }
        }
        catch (Exception ex)
        {
            if (string.IsNullOrWhiteSpace(_prefs.TpuSchoolName))
            {
                TxtSelectedSchool.Text = "Список школ недоступен";
            }
            if (string.IsNullOrWhiteSpace(_prefs.TpuGroupName))
            {
                TxtSelectedGroup.Text = "Выберите группу позже";
            }
            LblTpuSyncStatus.Text = $"Не удалось загрузить каталог ТПУ: {ex.Message}";
        }
    }

    private void RenderSchoolList()
    {
        SchoolListPanel.Children.Clear();
        foreach (var school in _schools)
        {
            bool selected = _prefs.TpuSchoolId == school.Id;
            var label = new TextBlock
            {
                Text = school.Name,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (selected) label.Foreground = System.Windows.Media.Brushes.White;
            else label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var btn = new Button
            {
                Content = label,
                Style = (Style)FindResource("FlatPillButton"),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = school.Name,
            };
            btn.SetResourceReference(BackgroundProperty, selected ? "PurpleGradBrush" : "CardBgBrush");

            btn.Click += async (_, _) => await SelectSchoolAsync(school);
            SchoolListPanel.Children.Add(btn);
        }
    }

    private async Task SelectSchoolAsync(TpuSchool school)
    {
        bool sameSchool = _prefs.TpuSchoolId == school.Id;
        _prefs.TpuSchoolId = school.Id;
        _prefs.TpuSchoolName = school.Name;
        TxtSelectedSchool.Text = school.Name;

        SetSchoolListOpen(false);
        RenderSchoolList();

        if (!sameSchool)
        {
            _prefs.TpuGroupName = string.Empty;
            _selectedCourseFilter = null;
            TxtGroupSearch.Text = string.Empty;
        }

        await LoadGroupsForSchoolAsync(school.Id, autoOpenPicker: true);
    }

    private async Task LoadGroupsForSchoolAsync(int schoolId, bool autoOpenPicker)
    {
        _isLoadingGroups = true;
        BtnPickGroup.IsEnabled = false;
        TxtSelectedGroup.Text = "Загрузка групп…";

        try
        {
            _currentGroups = await TpuScheduleService.FetchGroupsForSchoolAsync(schoolId);
            var matched = FindSelectedGroup(_currentGroups);

            if (matched is not null)
            {
                _prefs.TpuGroupName = matched.GroupName;
                TxtSelectedGroup.Text = string.IsNullOrWhiteSpace(matched.Specialty)
                    ? $"{matched.GroupName} · {matched.Course} курс"
                    : $"{matched.GroupName} · {matched.Course} курс — {matched.Specialty}";
            }
            else if (!string.IsNullOrWhiteSpace(_prefs.TpuGroupName))
            {
                TxtSelectedGroup.Text = _prefs.TpuGroupName;
            }
            else
            {
                TxtSelectedGroup.Text = _currentGroups.Count > 0
                    ? $"Выберите группу ({_currentGroups.Count})"
                    : "Групп не найдено";
            }

            RenderCourseFilterPills();
            RenderGroupChips();

            if (autoOpenPicker && _currentGroups.Count > 0)
            {
                SetGroupPickerOpen(true);
                TxtGroupSearch.Focus();
            }
        }
        catch (Exception ex)
        {
            TxtSelectedGroup.Text = string.IsNullOrWhiteSpace(_prefs.TpuGroupName) ? "Ошибка загрузки групп" : _prefs.TpuGroupName;
            LblTpuSyncStatus.Text = $"Не удалось загрузить группы школы: {ex.Message}";
        }
        finally
        {
            _isLoadingGroups = false;
            BtnPickGroup.IsEnabled = true;
        }
    }

    private TpuGroupOption? FindSelectedGroup(IReadOnlyList<TpuGroupOption> groups)
    {
        if (!string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl))
        {
            var byUrl = groups.FirstOrDefault(g =>
                string.Equals(g.Url.TrimEnd('/'), _prefs.TpuScheduleUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
            if (byUrl is not null) return byUrl;
        }
        if (!string.IsNullOrWhiteSpace(_prefs.TpuGroupName))
        {
            return groups.FirstOrDefault(g =>
                string.Equals(g.GroupName, _prefs.TpuGroupName, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private void RenderCourseFilterPills()
    {
        CourseFilterPanel.Children.Clear();
        var courses = _currentGroups.Select(g => g.Course).Distinct().OrderBy(c => c).ToList();
        if (courses.Count <= 1)
        {
            CourseFilterPanel.Visibility = Visibility.Collapsed;
            return;
        }
        CourseFilterPanel.Visibility = Visibility.Visible;

        AddCoursePill(null, "Все");
        foreach (int c in courses)
        {
            AddCoursePill(c, $"{c} курс");
        }
    }

    private void AddCoursePill(int? course, string label)
    {
        bool active = _selectedCourseFilter == course;
        var pill = new Button
        {
            Content = label,
            Style = (Style)FindResource("FlatPillButton"),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(0, 0, 5, 4),
            FontSize = 11,
        };
        if (active) pill.Foreground = System.Windows.Media.Brushes.White;
        else pill.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        pill.SetResourceReference(BackgroundProperty, active ? "PurpleGradBrush" : "CardBgBrush");
        pill.Click += (_, _) =>
        {
            _selectedCourseFilter = course;
            RenderCourseFilterPills();
            RenderGroupChips();
        };
        CourseFilterPanel.Children.Add(pill);
    }

    private void RenderGroupChips()
    {
        GroupChipsPanel.Children.Clear();
        string query = TxtGroupSearch.Text.Trim();

        var filtered = _currentGroups
            .Where(g => !_selectedCourseFilter.HasValue || g.Course == _selectedCourseFilter.Value)
            .Where(g => string.IsNullOrEmpty(query)
                || g.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || g.Specialty.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (filtered.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = "Группы по фильтру не найдены",
                FontSize = 11.5,
                Margin = new Thickness(2, 4, 2, 4),
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            GroupChipsPanel.Children.Add(emptyText);
            return;
        }

        foreach (var group in filtered)
        {
            bool selected = string.Equals(group.Url.TrimEnd('/'), _prefs.TpuScheduleUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                || string.Equals(group.GroupName, _prefs.TpuGroupName, StringComparison.OrdinalIgnoreCase);

            var chip = new Button
            {
                Content = group.GroupName,
                Style = (Style)FindResource("FlatPillButton"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 6, 6),
                FontSize = 11.5,
                ToolTip = string.IsNullOrWhiteSpace(group.Specialty)
                    ? $"{group.GroupName} · {group.Course} курс"
                    : $"{group.GroupName} · {group.Course} курс\n{group.Specialty}",
            };
            if (selected) chip.Foreground = System.Windows.Media.Brushes.White;
            else chip.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
            chip.SetResourceReference(BackgroundProperty, selected ? "PurpleGradBrush" : "CardBgBrush");
            chip.Click += (_, _) => SelectGroup(group);
            GroupChipsPanel.Children.Add(chip);
        }
    }

    private void SelectGroup(TpuGroupOption group)
    {
        _prefs.TpuScheduleUrl = group.Url;
        _prefs.TpuGroupName = group.GroupName;
        TxtSelectedGroup.Text = string.IsNullOrWhiteSpace(group.Specialty)
            ? $"{group.GroupName} · {group.Course} курс"
            : $"{group.GroupName} · {group.Course} курс — {group.Specialty}";

        SetGroupPickerOpen(false);
        RenderGroupChips();

        LblTpuSyncStatus.Text = $"Выбрана группа {group.GroupName} — нажмите «Синхронизировать» или «Сохранить»";
    }

    private void SetSchoolListOpen(bool open)
    {
        SchoolListBorder.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        TxtSchoolChevron.Text = open ? "▴" : "▾";
        if (open)
        {
            GroupPickerBorder.Visibility = Visibility.Collapsed;
            TxtGroupChevron.Text = "▾";
        }
    }

    private void SetGroupPickerOpen(bool open)
    {
        GroupPickerBorder.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        TxtGroupChevron.Text = open ? "▴" : "▾";
        if (open)
        {
            SchoolListBorder.Visibility = Visibility.Collapsed;
            TxtSchoolChevron.Text = "▾";
        }
    }

    private void BtnPickSchool_Click(object sender, RoutedEventArgs e)
    {
        if (_schools.Count == 0)
        {
            _ = LoadCatalogOnOpenAsync();
            return;
        }
        SetSchoolListOpen(SchoolListBorder.Visibility != Visibility.Visible);
    }

    private void BtnPickGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoadingGroups) return;
        if (_currentGroups.Count == 0)
        {
            if (_prefs.TpuSchoolId.HasValue)
            {
                _ = LoadGroupsForSchoolAsync(_prefs.TpuSchoolId.Value, autoOpenPicker: true);
            }
            else
            {
                SetSchoolListOpen(true);
            }
            return;
        }
        bool nextOpen = GroupPickerBorder.Visibility != Visibility.Visible;
        SetGroupPickerOpen(nextOpen);
        if (nextOpen)
        {
            TxtGroupSearch.Focus();
        }
    }

    private void TxtGroupSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtGroupSearchHint.Visibility = string.IsNullOrEmpty(TxtGroupSearch.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_initialized)
        {
            RenderGroupChips();
        }
    }

    private void SyncThemeButtons()
    {
        bool light = !string.Equals(_prefs.Theme, "dark", StringComparison.OrdinalIgnoreCase);

        BtnLightTheme.SetResourceReference(BackgroundProperty, light ? "PurpleGradBrush" : "CardBgBrush");
        if (light) BtnLightTheme.Foreground = System.Windows.Media.Brushes.White;
        else BtnLightTheme.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");

        BtnDarkTheme.SetResourceReference(BackgroundProperty, !light ? "PurpleGradBrush" : "CardBgBrush");
        if (!light) BtnDarkTheme.Foreground = System.Windows.Media.Brushes.White;
        else BtnDarkTheme.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnLightTheme_Click(object sender, RoutedEventArgs e)
    {
        _prefs.Theme = "light";
        _onLiveUpdate(ClonePrefs(_prefs));
        SyncThemeButtons();
    }

    private void BtnDarkTheme_Click(object sender, RoutedEventArgs e)
    {
        _prefs.Theme = "dark";
        _onLiveUpdate(ClonePrefs(_prefs));
        SyncThemeButtons();
    }

    public static double ComputeOpacityForPosition(
        double clickX,
        double trackWidth,
        double min = 0.74,
        double max = 0.98,
        double step = 0.02)
    {
        if (trackWidth <= 1) return min;
        const double thumbHalf = 9.0;
        double usableWidth = Math.Max(1.0, trackWidth - thumbHalf * 2.0);
        double ratio = Math.Clamp((clickX - thumbHalf) / usableWidth, 0.0, 1.0);
        double raw = min + ratio * (max - min);
        double snapped = min + Math.Round((raw - min) / step) * step;
        return Math.Round(Math.Clamp(snapped, min, max), 2);
    }

    private void ApplyOpacityFromPointer(double pointerX)
    {
        double val = ComputeOpacityForPosition(
            pointerX,
            SliderOpacity.ActualWidth,
            SliderOpacity.Minimum,
            SliderOpacity.Maximum,
            SliderOpacity.TickFrequency);
        if (Math.Abs(SliderOpacity.Value - val) > 0.0001)
        {
            SliderOpacity.Value = val;
        }
    }

    private void SliderOpacity_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingOpacity = true;
        SliderOpacity.CaptureMouse();
        ApplyOpacityFromPointer(e.GetPosition(SliderOpacity).X);
        e.Handled = true;
    }

    private void SliderOpacity_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingOpacity || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyOpacityFromPointer(e.GetPosition(SliderOpacity).X);
        e.Handled = true;
    }

    private void SliderOpacity_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingOpacity = false;
        if (SliderOpacity.IsMouseCaptured) SliderOpacity.ReleaseMouseCapture();
    }

    private void SliderOpacity_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isDraggingOpacity = false;
    }

    private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized) return;
        _prefs.GlassOpacity = SliderOpacity.Value;
        LblOpacity.Text = $"{Math.Round(SliderOpacity.Value * 100)}%";
        _onLiveUpdate(ClonePrefs(_prefs));
    }

    private void FlipParity_Click(object sender, RoutedEventArgs e)
    {
        _onFlipParity();
        _prefs.ParityAnchorIsEven = !_prefs.ParityAnchorIsEven;
        string parity = RecurrenceService.GetWeekParity(
            DateOnly.FromDateTime(DateTime.Now),
            DateOnly.Parse(_prefs.ParityAnchorMondayIso),
            _prefs.ParityAnchorIsEven
        );
        LblParityStatus.Text = $"Сейчас: {(parity == "even" ? "Чётная неделя" : "Нечётная неделя")}";
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_clearArmed)
        {
            _clearArmed = true;
            BtnClearAll.Content = "Точно очистить всё?";
            return;
        }
        _onClearData();
        _clearArmed = false;
        BtnClearAll.Content = "Очищено ✓";
    }

    private async void SyncTpuNow_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_prefs.TpuScheduleUrl))
        {
            LblTpuSyncStatus.Text = "Сначала выберите инженерную школу и группу";
            SetSchoolListOpen(true);
            return;
        }

        bool replaceAll = !string.Equals(_prefs.TpuScheduleUrl, _syncedUrl ?? _initialTpuUrl, StringComparison.OrdinalIgnoreCase);
        BtnSyncTpuNow.IsEnabled = false;
        BtnSyncTpuNow.Content = "Загрузка…";
        try
        {
            await _onSyncTpu(ClonePrefs(_prefs), replaceAll);
            _syncedUrl = _prefs.TpuScheduleUrl;
            NeedsTpuSyncAfterSave = false;
            LblTpuSyncStatus.Text = string.IsNullOrWhiteSpace(_prefs.TpuGroupName)
                ? "✓ Расписание ТПУ обновлено"
                : $"✓ Расписание группы {_prefs.TpuGroupName} обновлено";
        }
        catch (Exception ex)
        {
            LblTpuSyncStatus.Text = $"Ошибка: {ex.Message}";
        }
        finally
        {
            BtnSyncTpuNow.IsEnabled = true;
            BtnSyncTpuNow.Content = "Синхронизировать";
        }
    }

    private void RenderSyncState(string? overrideStatus = null)
    {
        if (string.IsNullOrWhiteSpace(TxtSyncServerUrl.Text))
        {
            TxtSyncServerUrl.Text = _syncConfig.ServerUrl;
        }

        bool signedIn = _syncConfig.IsSignedIn;
        PanelSyncSignedOut.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        PanelSyncSignedIn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        LblSyncBadge.Text = signedIn ? $"@{_syncConfig.Username}" : "Не подключено";
        LblSyncAccountInfo.Text = signedIn
            ? $"Аккаунт: @{_syncConfig.Username} · версия v{_syncConfig.Cursor}"
            : string.Empty;

        if (!string.IsNullOrWhiteSpace(overrideStatus))
        {
            LblCloudSyncStatus.Text = overrideStatus;
        }
        else if (signedIn)
        {
            string timeText = DateTime.TryParse(
                _syncConfig.LastSyncIso,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var dt)
                ? dt.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)
                : "не выполнена";
            LblCloudSyncStatus.Text = $"Последняя синхронизация: {timeText} · веб: {_syncConfig.ServerUrl}/weekpulse";
        }
        else
        {
            LblCloudSyncStatus.Text = $"Веб-доступ с телефона: {_syncConfig.ServerUrl}/weekpulse";
        }
    }

    private void SetSyncBusy(bool busy)
    {
        BtnSyncLogin.IsEnabled = !busy;
        BtnSyncRegister.IsEnabled = !busy;
        BtnSyncCloudNow.IsEnabled = !busy;
        BtnSyncLogout.IsEnabled = !busy;
    }

    private async void BtnSyncLogin_Click(object sender, RoutedEventArgs e) => await RunAuthAsync(isRegister: false);

    private async void BtnSyncRegister_Click(object sender, RoutedEventArgs e) => await RunAuthAsync(isRegister: true);

    private async Task RunAuthAsync(bool isRegister)
    {
        if (_onAuthSync is null) return;
        SetSyncBusy(true);
        LblCloudSyncStatus.Text = isRegister ? "Регистрация и первичная синхронизация…" : "Вход и синхронизация…";
        try
        {
            _syncConfig = await _onAuthSync(
                TxtSyncServerUrl.Text,
                TxtSyncUsername.Text,
                TxtSyncPassword.Password,
                isRegister);
            TxtSyncPassword.Password = string.Empty;
            RenderSyncState($"✓ Синхронизировано · v{_syncConfig.Cursor}");
        }
        catch (Exception ex)
        {
            LblCloudSyncStatus.Text = $"Ошибка: {ex.Message}";
        }
        finally
        {
            SetSyncBusy(false);
        }
    }

    private async void BtnSyncCloudNow_Click(object sender, RoutedEventArgs e)
    {
        if (_onSyncCloudNow is null) return;
        SetSyncBusy(true);
        LblCloudSyncStatus.Text = "Синхронизация…";
        try
        {
            SyncResult res = await _onSyncCloudNow(TxtSyncServerUrl.Text);
            _syncConfig.ServerUrl = SyncService.NormalizeServerUrl(TxtSyncServerUrl.Text);
            _syncConfig.Cursor = res.NewCursor;
            _syncConfig.LastSyncIso = res.SyncedAtIso;
            RenderSyncState($"✓ Синхронизировано (v{res.NewCursor})");
        }
        catch (Exception ex)
        {
            LblCloudSyncStatus.Text = $"Ошибка: {ex.Message}";
        }
        finally
        {
            SetSyncBusy(false);
        }
    }

    private async void BtnSyncLogout_Click(object sender, RoutedEventArgs e)
    {
        if (_onLogoutSync is null) return;
        SetSyncBusy(true);
        try
        {
            await _onLogoutSync();
            _syncConfig.Token = string.Empty;
            _syncConfig.Username = string.Empty;
            _syncConfig.Cursor = 0;
            _syncConfig.LastSyncIso = string.Empty;
            RenderSyncState("Аккаунт отключён (локальные заметки сохранены)");
        }
        catch (Exception ex)
        {
            LblCloudSyncStatus.Text = $"Ошибка: {ex.Message}";
        }
        finally
        {
            SetSyncBusy(false);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!string.Equals(_prefs.TpuScheduleUrl, _syncedUrl ?? _initialTpuUrl, StringComparison.OrdinalIgnoreCase))
        {
            NeedsTpuSyncAfterSave = true;
        }

        if (_onSaveSyncUrl is not null && !string.IsNullOrWhiteSpace(TxtSyncServerUrl.Text))
        {
            try
            {
                _onSaveSyncUrl(SyncService.NormalizeServerUrl(TxtSyncServerUrl.Text));
            }
            catch
            {
                // Ignore malformed URL on passive save
            }
        }

        _onLiveUpdate(ClonePrefs(_prefs));
        DialogResult = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

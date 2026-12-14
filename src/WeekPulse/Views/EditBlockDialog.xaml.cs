using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Views;

public enum EditBlockResultAction
{
    Cancel,
    Save,
    Delete,
}

public partial class EditBlockDialog : Window
{
    private readonly WeekPulseDb _db;
    private readonly string _ownerKind;
    private readonly long _ownerId;
    private readonly bool _usesExactDate;
    private readonly System.Windows.Controls.Button[] _dayPillButtons = new System.Windows.Controls.Button[7];
    private readonly System.Windows.Controls.Button[] _recDayButtons = new System.Windows.Controls.Button[7];
    private readonly List<(string Key, System.Windows.Controls.Button Btn)> _recParityButtons = [];
    private readonly List<(string Sticker, System.Windows.Controls.Button Btn)> _slotSwatches = [];
    private readonly List<(string Sticker, System.Windows.Controls.Button Btn)> _classSwatches = [];

    private DateOnly _selectedDate;
    private int _selectedRecDay;
    private string _selectedRecParity = "all";
    private string _selectedSticker = "butter";
    private bool _deleteArmed;
    private bool _suppressDateEvents;

    public EditBlockResultAction ResultAction { get; private set; } = EditBlockResultAction.Cancel;
    public bool AttachmentsChanged { get; private set; }
    public string BlockTitle => TxtTitle.Text.Trim();
    public DateOnly SelectedDate => _selectedDate;
    public int SelectedDayOfWeek => _usesExactDate
        ? RecurrenceService.ToMondayZeroWeekday(_selectedDate.DayOfWeek)
        : _selectedRecDay;
    public string SelectedParityRule => _selectedRecParity;
    public int StartMinutes => TimeRangePicker.StartMinutes;
    public int EndMinutes => TimeRangePicker.EndMinutes;
    public int MappedSlotIndex => TimeRangePicker.MappedSlotIndex;
    public bool IsUrgent => ChkUrgent.IsChecked == true;
    public string RoomText => TxtRoom.Text.Trim();
    public string TeacherText => TxtTeacher.Text.Trim();
    public string SelectedSticker => _selectedSticker;

    public EditBlockDialog(WeekPulseDb db, SlotTask task)
    {
        _db = db;
        _ownerKind = "slot_task";
        _ownerId = task.Id;
        _usesExactDate = true;
        _selectedSticker = string.IsNullOrWhiteSpace(task.Sticker) ? "butter" : task.Sticker;
        InitializeComponent();
        SourceInitialized += (_, _) => DesktopPinHelper.ApplyToolWindowStyle(this);

        _selectedDate = DateOnly.TryParseExact(task.DateIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : DateOnly.FromDateTime(DateTime.Now);

        TxtDialogSub.Text = "Задача на неделе";
        TxtTitle.Text = task.Title;
        ChkUrgent.IsChecked = task.IsUrgent;

        PanelExactDate.Visibility = Visibility.Visible;
        PanelRecurringDay.Visibility = Visibility.Collapsed;
        PanelSlotExtra.Visibility = Visibility.Visible;
        PanelClassExtra.Visibility = Visibility.Collapsed;

        BuildDayPills();
        BuildSwatches();
        SetExactDate(_selectedDate);
        RefreshFilesButtonLabel();

        var (sMin, eMin) = RecurrenceService.GetEffectiveRange(task);
        TimeRangePicker.SetRange(sMin, eMin);

        Loaded += (_, _) =>
        {
            TxtTitle.Focus();
            TxtTitle.SelectAll();
        };
    }

    public EditBlockDialog(WeekPulseDb db, ClassScheduleItem cls, DateOnly weekMonday)
    {
        _db = db;
        _ownerKind = "class_item";
        _ownerId = cls.Id;
        _usesExactDate = !string.IsNullOrWhiteSpace(cls.ExactDateIso);
        _selectedRecDay = Math.Clamp(cls.DayOfWeek, 0, 6);
        _selectedRecParity = string.IsNullOrWhiteSpace(cls.ParityRule) ? "all" : cls.ParityRule;
        _selectedSticker = string.IsNullOrWhiteSpace(cls.Sticker) ? "mint" : cls.Sticker;
        InitializeComponent();
        SourceInitialized += (_, _) => DesktopPinHelper.ApplyToolWindowStyle(this);

        if (_usesExactDate && DateOnly.TryParseExact(cls.ExactDateIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            _selectedDate = parsedDate;
        }
        else
        {
            _selectedDate = weekMonday.AddDays(Math.Clamp(cls.DayOfWeek, 0, 6));
        }

        TxtDialogSub.Text = cls.Source == "tpu"
            ? "Занятие из расписания ТПУ"
            : (_usesExactDate ? "Занятие на конкретную дату" : "Повторяющееся занятие");
        TxtTitle.Text = cls.Title;
        TxtRoom.Text = cls.Room;
        TxtTeacher.Text = cls.Teacher;

        PanelExactDate.Visibility = _usesExactDate ? Visibility.Visible : Visibility.Collapsed;
        PanelRecurringDay.Visibility = _usesExactDate ? Visibility.Collapsed : Visibility.Visible;
        PanelSlotExtra.Visibility = Visibility.Collapsed;
        PanelClassExtra.Visibility = Visibility.Visible;

        BuildDayPills();
        BuildRecurringPills();
        BuildSwatches();
        SetExactDate(_selectedDate);
        RefreshFilesButtonLabel();

        var (sMin, eMin) = RecurrenceService.GetEffectiveRange(cls);
        TimeRangePicker.SetRange(sMin, eMin);

        Loaded += (_, _) =>
        {
            TxtTitle.Focus();
            TxtTitle.SelectAll();
        };
    }

    private void RefreshFilesButtonLabel()
    {
        int count = _db.GetAttachments(_ownerKind, _ownerId).Count;
        BtnFiles.Content = count > 0 ? $"📎 Файлы ({count})" : "📎 Файлы";
    }

    private void OpenFiles_Click(object sender, RoutedEventArgs e)
    {
        var filesDlg = new TaskFilesDialog(_db, _ownerKind, _ownerId, TxtTitle.Text.Trim()) { Owner = this };
        filesDlg.ShowDialog();
        if (filesDlg.HasChanges)
        {
            AttachmentsChanged = true;
            RefreshFilesButtonLabel();
        }
    }

    private void BuildDayPills()
    {
        DayPillsGrid.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            int capturedDay = i;
            var btn = new System.Windows.Controls.Button
            {
                Content = ScheduleDefaults.DayShorts[i],
                Margin = new Thickness(i == 0 ? 0 : 2, 0, i == 6 ? 0 : 2, 0),
                Padding = new Thickness(0, 6, 0, 6),
                FontSize = 11.5,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                DateOnly mon = RecurrenceService.MondayOfWeek(_selectedDate);
                SetExactDate(mon.AddDays(capturedDay));
            };
            _dayPillButtons[i] = btn;
            DayPillsGrid.Children.Add(btn);
        }
    }

    private void BuildRecurringPills()
    {
        RecurringDayPillsGrid.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            int capturedDay = i;
            var btn = new System.Windows.Controls.Button
            {
                Content = ScheduleDefaults.DayShorts[i],
                Margin = new Thickness(i == 0 ? 0 : 2, 0, i == 6 ? 0 : 2, 0),
                Padding = new Thickness(0, 6, 0, 6),
                FontSize = 11.5,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                _selectedRecDay = capturedDay;
                SyncRecurringPills();
            };
            _recDayButtons[i] = btn;
            RecurringDayPillsGrid.Children.Add(btn);
        }

        RecurringParityPillsGrid.Children.Clear();
        _recParityButtons.Clear();
        (string Key, string Label)[] parities =
        [
            ("all", "Каждую неделю"),
            ("even", "Чётная"),
            ("odd", "Нечётная"),
        ];
        for (int i = 0; i < parities.Length; i++)
        {
            var (key, label) = parities[i];
            var btn = new System.Windows.Controls.Button
            {
                Content = label,
                Margin = new Thickness(i == 0 ? 0 : 3, 0, i == parities.Length - 1 ? 0 : 3, 0),
                Padding = new Thickness(0, 6, 0, 6),
                FontSize = 11.5,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                _selectedRecParity = key;
                SyncRecurringPills();
            };
            _recParityButtons.Add((key, btn));
            RecurringParityPillsGrid.Children.Add(btn);
        }
        SyncRecurringPills();
    }

    private void SyncRecurringPills()
    {
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        for (int i = 0; i < 7; i++)
        {
            bool active = i == _selectedRecDay;
            _recDayButtons[i].Background = active ? activeBg : normalBg;
            _recDayButtons[i].Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }
        foreach (var (key, btn) in _recParityButtons)
        {
            bool active = string.Equals(key, _selectedRecParity, StringComparison.OrdinalIgnoreCase);
            btn.Background = active ? activeBg : normalBg;
            btn.Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }
    }

    private void BuildSwatches()
    {
        SlotSwatchesPanel.Children.Clear();
        ClassSwatchesPanel.Children.Clear();
        _slotSwatches.Clear();
        _classSwatches.Clear();

        (string Key, string Tip, string BgRes, string FgRes)[] choices =
        [
            ("butter", "Жёлтый", "StickerButterBg", "StickerButterFg"),
            ("mint", "Мятный", "StickerMintBg", "StickerMintFg"),
            ("sky", "Небесный", "StickerSkyBg", "StickerSkyFg"),
            ("orchid", "Сиреневый", "StickerOrchidBg", "StickerOrchidFg"),
            ("coral", "Коралл", "StickerCoralBg", "StickerCoralFg"),
            ("lavender", "Лаванда", "StickerLavenderBg", "StickerLavenderFg"),
        ];

        foreach (var (key, tip, bgRes, fgRes) in choices)
        {
            var bgBrush = (System.Windows.Media.Brush)FindResource(bgRes);
            var fgBrush = (System.Windows.Media.Brush)FindResource(fgRes);

            var sBtn = CreateSwatchButton(tip, bgBrush, fgBrush);
            sBtn.Click += (_, _) => { _selectedSticker = key; SyncSwatches(); };
            _slotSwatches.Add((key, sBtn));
            SlotSwatchesPanel.Children.Add(sBtn);

            var cBtn = CreateSwatchButton(tip, bgBrush, fgBrush);
            cBtn.Click += (_, _) => { _selectedSticker = key; SyncSwatches(); };
            _classSwatches.Add((key, cBtn));
            ClassSwatchesPanel.Children.Add(cBtn);
        }

        SyncSwatches();
    }

    private System.Windows.Controls.Button CreateSwatchButton(string tip, System.Windows.Media.Brush bg, System.Windows.Media.Brush fg)
    {
        return new System.Windows.Controls.Button
        {
            Width = 24,
            Height = 24,
            Margin = new Thickness(4, 0, 0, 0),
            Background = bg,
            Foreground = fg,
            ToolTip = tip,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(2),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BorderSoftBrush"),
            Template = CreateSwatchTemplate(),
        };
    }

    private static ControlTemplate CreateSwatchTemplate()
    {
        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        border.AppendChild(cp);
        template.VisualTree = border;
        return template;
    }

    private void SyncSwatches()
    {
        var accent = (System.Windows.Media.Brush)FindResource("AccentBrush");
        var soft = (System.Windows.Media.Brush)FindResource("BorderSoftBrush");

        foreach (var (key, btn) in _slotSwatches.Concat(_classSwatches))
        {
            bool active = string.Equals(key, _selectedSticker, StringComparison.OrdinalIgnoreCase);
            btn.BorderBrush = active ? accent : soft;
            btn.BorderThickness = new Thickness(active ? 2.5 : 1);
            btn.Content = active ? "✓" : "";
            btn.FontSize = 11;
            btn.FontWeight = FontWeights.Bold;
        }
    }

    private void SetExactDate(DateOnly date)
    {
        _selectedDate = date;
        _suppressDateEvents = true;
        DpDate.SelectedDate = date.ToDateTime(TimeOnly.MinValue);
        _suppressDateEvents = false;

        int activeWd = RecurrenceService.ToMondayZeroWeekday(date.DayOfWeek);
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        for (int i = 0; i < 7; i++)
        {
            bool active = i == activeWd;
            _dayPillButtons[i].Background = active ? activeBg : normalBg;
            _dayPillButtons[i].Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void PrevDay_Click(object sender, RoutedEventArgs e) => SetExactDate(_selectedDate.AddDays(-1));
    private void NextDay_Click(object sender, RoutedEventArgs e) => SetExactDate(_selectedDate.AddDays(1));

    private void DpDate_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressDateEvents || DpDate.SelectedDate is null) return;
        SetExactDate(DateOnly.FromDateTime(DpDate.SelectedDate.Value));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!_deleteArmed)
        {
            _deleteArmed = true;
            BtnDelete.Content = "Точно удалить?";
            return;
        }
        ResultAction = EditBlockResultAction.Delete;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        ResultAction = EditBlockResultAction.Cancel;
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtTitle.Text))
        {
            TxtTitle.Focus();
            return;
        }
        TimeRangePicker.CommitTypedValues();
        ResultAction = EditBlockResultAction.Save;
        DialogResult = true;
        Close();
    }
}

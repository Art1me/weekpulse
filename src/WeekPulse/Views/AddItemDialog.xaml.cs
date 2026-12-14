using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Views;

public enum AddDialogMode
{
    Slot,
    Pair,
    Board,
}

public partial class AddItemDialog : Window
{
    private AddDialogMode _mode;
    private int _selectedDayOfWeek;
    private string _selectedParityRule = "all";
    private string _selectedSlotSticker = "butter";
    private string _selectedBoardSticker = "mint";
    private string _selectedBoardGroup = "study";

    private readonly System.Windows.Controls.Button[] _dayButtons = new System.Windows.Controls.Button[7];
    private readonly List<(string Key, System.Windows.Controls.Button Btn)> _parityButtons = [];
    private readonly List<(string Key, System.Windows.Controls.Button Btn)> _boardGroupButtons = [];
    private readonly List<(string Sticker, System.Windows.Controls.Button Btn)> _slotSwatches = [];
    private readonly List<(string Sticker, System.Windows.Controls.Button Btn)> _boardSwatches = [];

    public AddDialogMode ResultMode => _mode;
    public string ItemTitle => TxtTitle.Text.Trim();
    public int SelectedDayOfWeek => _selectedDayOfWeek;
    public int SelectedSlotIndex => TimeRangePicker.MappedSlotIndex;
    public int StartMinutes => TimeRangePicker.StartMinutes;
    public int EndMinutes => TimeRangePicker.EndMinutes;
    public bool IsUrgent => ChkUrgent.IsChecked == true;
    public string RoomText => TxtRoom.Text.Trim();
    public string SelectedParityRule => _selectedParityRule;
    public string SelectedSticker => _mode == AddDialogMode.Board ? _selectedBoardSticker : _selectedSlotSticker;
    public string SelectedBoardGroup => _selectedBoardGroup;
    public List<string> PendingAttachmentPaths { get; } = [];

    public int ShiftWorkDays => int.TryParse(TxtShiftWork.Text, out int v) ? Math.Clamp(v, 1, 30) : 2;
    public int ShiftOffDays => int.TryParse(TxtShiftOff.Text, out int v) ? Math.Clamp(v, 1, 30) : 2;
    public string? ShiftAnchorIso => DateOnly.TryParseExact(TxtShiftAnchor.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : null;

    public AddItemDialog(
        AddDialogMode initialMode = AddDialogMode.Slot,
        int dayOfWeek = 0,
        int slotIndex = 4,
        int? customStartMinutes = null,
        int durationMinutes = 60)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DesktopPinHelper.ApplyToolWindowStyle(this);

        _selectedDayOfWeek = Math.Clamp(dayOfWeek, 0, 6);
        BuildDayPills();
        BuildParityPills();
        BuildBoardGroupPills();
        BuildStickerSwatches();

        if (customStartMinutes.HasValue)
        {
            TimeRangePicker.SetHalfHourRange(customStartMinutes.Value, durationMinutes);
        }
        else if (initialMode == AddDialogMode.Pair)
        {
            TimeRangePicker.SetFromSlot(slotIndex);
        }
        else
        {
            var (defStart, _) = RecurrenceService.GetSlotDefaultMinutes(slotIndex);
            TimeRangePicker.SetHalfHourRange(defStart, durationMinutes);
        }

        TxtShiftAnchor.Text = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SetMode(initialMode);
        Loaded += (_, _) => TxtTitle.Focus();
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
                FontSize = 12,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                _selectedDayOfWeek = capturedDay;
                SyncDayPills();
            };
            _dayButtons[i] = btn;
            DayPillsGrid.Children.Add(btn);
        }
        SyncDayPills();
    }

    private void SyncDayPills()
    {
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        for (int i = 0; i < 7; i++)
        {
            bool active = i == _selectedDayOfWeek;
            _dayButtons[i].Background = active ? activeBg : normalBg;
            _dayButtons[i].Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }
    }

    private void BuildParityPills()
    {
        ParityPillsGrid.Children.Clear();
        _parityButtons.Clear();
        (string Key, string Label)[] options =
        [
            ("all", "Всегда"),
            ("even", "Чётная"),
            ("odd", "Нечётная"),
            ("shift", "Смена"),
        ];
        for (int i = 0; i < options.Length; i++)
        {
            var (key, label) = options[i];
            var btn = new System.Windows.Controls.Button
            {
                Content = label,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, i == options.Length - 1 ? 0 : 2, 0),
                Padding = new Thickness(0, 5, 0, 5),
                FontSize = 11.5,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                _selectedParityRule = key;
                SyncParityPills();
            };
            _parityButtons.Add((key, btn));
            ParityPillsGrid.Children.Add(btn);
        }
        SyncParityPills();
    }

    private void SyncParityPills()
    {
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        foreach (var (key, btn) in _parityButtons)
        {
            bool active = key == _selectedParityRule;
            btn.Background = active ? activeBg : normalBg;
            btn.Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }

        bool isShift = _selectedParityRule == "shift";
        PanelShiftExtra.Visibility = isShift ? Visibility.Visible : Visibility.Collapsed;
        DayPillsGrid.IsEnabled = !isShift;
        DayPillsGrid.Opacity = isShift ? 0.45 : 1.0;
    }

    private void BuildBoardGroupPills()
    {
        BoardGroupPillsGrid.Children.Clear();
        _boardGroupButtons.Clear();
        (string Key, string Label)[] options =
        [
            ("study", "Учёба"),
            ("work", "Работа"),
            ("life", "Личное"),
        ];
        for (int i = 0; i < options.Length; i++)
        {
            var (key, label) = options[i];
            var btn = new System.Windows.Controls.Button
            {
                Content = label,
                Margin = new Thickness(i == 0 ? 0 : 3, 0, i == options.Length - 1 ? 0 : 3, 0),
                Padding = new Thickness(0, 6, 0, 6),
                FontSize = 12,
                Style = (Style)FindResource("FlatPillButton"),
            };
            btn.Click += (_, _) =>
            {
                _selectedBoardGroup = key;
                SyncBoardGroupPills();
            };
            _boardGroupButtons.Add((key, btn));
            BoardGroupPillsGrid.Children.Add(btn);
        }
        SyncBoardGroupPills();
    }

    private void SyncBoardGroupPills()
    {
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        foreach (var (key, btn) in _boardGroupButtons)
        {
            bool active = key == _selectedBoardGroup;
            btn.Background = active ? activeBg : normalBg;
            btn.Foreground = active ? System.Windows.Media.Brushes.White : normalFg;
        }
    }

    private void BuildStickerSwatches()
    {
        SlotSwatchesPanel.Children.Clear();
        BoardSwatchesPanel.Children.Clear();
        _slotSwatches.Clear();
        _boardSwatches.Clear();

        (string Key, string Tip, string BgRes, string FgRes)[] choices =
        [
            ("butter", "Жёлтый (учёба)", "StickerButterBg", "StickerButterFg"),
            ("mint", "Мятный (пары)", "StickerMintBg", "StickerMintFg"),
            ("sky", "Небесный (дела)", "StickerSkyBg", "StickerSkyFg"),
            ("orchid", "Сиреневый", "StickerOrchidBg", "StickerOrchidFg"),
            ("coral", "Коралл (работа)", "StickerCoralBg", "StickerCoralFg"),
            ("lavender", "Лаванда (личное)", "StickerLavenderBg", "StickerLavenderFg"),
        ];

        foreach (var (key, tip, bgRes, fgRes) in choices)
        {
            var bgBrush = (System.Windows.Media.Brush)FindResource(bgRes);
            var fgBrush = (System.Windows.Media.Brush)FindResource(fgRes);

            var slotBtn = CreateSwatchButton(tip, bgBrush, fgBrush);
            slotBtn.Click += (_, _) => { _selectedSlotSticker = key; SyncSwatches(); };
            _slotSwatches.Add((key, slotBtn));
            SlotSwatchesPanel.Children.Add(slotBtn);

            var boardBtn = CreateSwatchButton(tip, bgBrush, fgBrush);
            boardBtn.Click += (_, _) => { _selectedBoardSticker = key; SyncSwatches(); };
            _boardSwatches.Add((key, boardBtn));
            BoardSwatchesPanel.Children.Add(boardBtn);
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

        foreach (var (key, btn) in _slotSwatches)
        {
            bool active = key == _selectedSlotSticker;
            btn.BorderBrush = active ? accent : soft;
            btn.BorderThickness = new Thickness(active ? 2.5 : 1);
            btn.Content = active ? "✓" : "";
            btn.FontSize = 11;
            btn.FontWeight = FontWeights.Bold;
        }

        foreach (var (key, btn) in _boardSwatches)
        {
            bool active = key == _selectedBoardSticker;
            btn.BorderBrush = active ? accent : soft;
            btn.BorderThickness = new Thickness(active ? 2.5 : 1);
            btn.Content = active ? "✓" : "";
            btn.FontSize = 11;
            btn.FontWeight = FontWeights.Bold;
        }
    }

    private void SetMode(AddDialogMode mode)
    {
        _mode = mode;

        BtnModeSlot.Background = mode == AddDialogMode.Slot ? (System.Windows.Media.Brush)FindResource("ActiveCardBgBrush") : System.Windows.Media.Brushes.Transparent;
        BtnModePair.Background = mode == AddDialogMode.Pair ? (System.Windows.Media.Brush)FindResource("ActiveCardBgBrush") : System.Windows.Media.Brushes.Transparent;
        BtnModeBoard.Background = mode == AddDialogMode.Board ? (System.Windows.Media.Brush)FindResource("ActiveCardBgBrush") : System.Windows.Media.Brushes.Transparent;

        PanelSlotOrPair.Visibility = mode == AddDialogMode.Board ? Visibility.Collapsed : Visibility.Visible;
        PanelBoardExtra.Visibility = mode == AddDialogMode.Board ? Visibility.Visible : Visibility.Collapsed;
        PanelPairExtra.Visibility = mode == AddDialogMode.Pair ? Visibility.Visible : Visibility.Collapsed;
        PanelSlotExtra.Visibility = mode == AddDialogMode.Slot ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnModeSlot_Click(object sender, RoutedEventArgs e) => SetMode(AddDialogMode.Slot);
    private void BtnModePair_Click(object sender, RoutedEventArgs e) => SetMode(AddDialogMode.Pair);
    private void BtnModeBoard_Click(object sender, RoutedEventArgs e) => SetMode(AddDialogMode.Board);

    private void AttachPendingFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Выберите файлы для задачи",
        };
        if (dlg.ShowDialog(this) == true)
        {
            AddPendingPaths(dlg.FileNames);
        }
    }

    private void DropZone_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void DropZone_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] dropped)
        {
            AddPendingPaths(dropped);
        }
    }

    private void AddPendingPaths(IEnumerable<string> paths)
    {
        foreach (string p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p) &&
                !PendingAttachmentPaths.Contains(p, StringComparer.OrdinalIgnoreCase))
            {
                PendingAttachmentPaths.Add(p);
            }
        }
        RenderPendingFiles();
    }

    private void RenderPendingFiles()
    {
        PendingFilesWrap.Children.Clear();
        PendingFilesWrap.Visibility = PendingAttachmentPaths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (string path in PendingAttachmentPaths)
        {
            string captured = path;
            string name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(name)) name = path;

            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = $"📎 {name}",
                FontSize = 10.5,
                Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            });
            var rm = new System.Windows.Controls.Button
            {
                Content = "✕",
                FontSize = 9,
                Margin = new Thickness(5, 0, 0, 0),
                Padding = new Thickness(3, 0, 3, 0),
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            rm.Click += (_, _) =>
            {
                PendingAttachmentPaths.Remove(captured);
                RenderPendingFiles();
            };
            row.Children.Add(rm);

            PendingFilesWrap.Children.Add(new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("CardBgBrush"),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 3, 5, 3),
                Margin = new Thickness(0, 0, 5, 4),
                Child = row,
            });
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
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
        DialogResult = true;
        Close();
    }
}

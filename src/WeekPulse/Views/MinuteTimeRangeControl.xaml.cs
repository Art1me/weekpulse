using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Views;

public partial class MinuteTimeRangeControl : System.Windows.Controls.UserControl
{
    private bool _suppressEvents;
    private bool _exactModeVisible;

    public int StartMinutes { get; private set; } = 16 * 60 + 30;
    public int EndMinutes { get; private set; } = 17 * 60 + 30;
    public int MappedSlotIndex => RecurrenceService.MapTimeToSlotIndex(StartMinutes);

    public event Action<int, int>? RangeChanged;

    public MinuteTimeRangeControl()
    {
        InitializeComponent();
        BuildBellPresets();
        SetHalfHourRange(16 * 60 + 30, 60);
    }

    private void BuildBellPresets()
    {
        BellPresetsPanel.Children.Clear();
        foreach (var sl in ScheduleDefaults.TimeSlots)
        {
            int idx = sl.Index;
            var btn = new System.Windows.Controls.Button
            {
                Content = sl.Start,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 4, 3),
                FontSize = 10.5,
                Style = (Style)FindResource("FlatPillButton"),
                ToolTip = $"Пара {idx + 1}: {sl.DisplayRange}",
            };
            btn.Click += (_, _) =>
            {
                var (s, e) = RecurrenceService.GetSlotDefaultMinutes(idx);
                SetRangeInternal(s, e, raiseEvent: true);
            };
            BellPresetsPanel.Children.Add(btn);
        }
    }

    public void SetHalfHourRange(int startMinutes, int durationMinutes = 60)
    {
        int snappedStart = RecurrenceService.SnapToHalfHour(startMinutes, 0, 23 * 60 + 30);
        int snappedEnd = Math.Clamp(snappedStart + Math.Max(30, durationMinutes), snappedStart + 30, 23 * 60 + 59);
        _exactModeVisible = false;
        SetRangeInternal(snappedStart, snappedEnd, raiseEvent: false);
    }

    public void SetFromSlot(int slotIndex)
    {
        var (s, e) = RecurrenceService.GetSlotDefaultMinutes(slotIndex);
        _exactModeVisible = (s % 30 != 0) || (e % 30 != 0);
        SetRangeInternal(s, e, raiseEvent: false);
    }

    public void SetRange(int startMinutes, int endMinutes)
    {
        _exactModeVisible = (startMinutes % 30 != 0) || (endMinutes % 30 != 0);
        SetRangeInternal(startMinutes, endMinutes, raiseEvent: false);
    }

    private void SetRangeInternal(int startMinutes, int endMinutes, bool raiseEvent)
    {
        int s = Math.Clamp(startMinutes, 0, 1438);
        int e = Math.Clamp(endMinutes, s + 1, 1439);
        StartMinutes = s;
        EndMinutes = e;

        _suppressEvents = true;
        TxtStartPreview.Text = RecurrenceService.FormatMinutes(s);
        TxtEndPreview.Text = RecurrenceService.FormatMinutes(e);
        TxtStartH.Text = (s / 60).ToString("00", CultureInfo.InvariantCulture);
        TxtStartM.Text = (s % 60).ToString("00", CultureInfo.InvariantCulture);
        TxtEndH.Text = (e / 60).ToString("00", CultureInfo.InvariantCulture);
        TxtEndM.Text = (e % 60).ToString("00", CultureInfo.InvariantCulture);
        LblDuration.Text = RecurrenceService.FormatDurationRu(e - s);

        SyncVisualHighlights();
        _suppressEvents = false;

        if (raiseEvent)
        {
            RangeChanged?.Invoke(StartMinutes, EndMinutes);
        }
    }

    private void SyncVisualHighlights()
    {
        var activeBg = (System.Windows.Media.Brush)FindResource("PurpleGradBrush");
        var normalBg = (System.Windows.Media.Brush)FindResource("CardBgBrush");
        var activeBtnBg = (System.Windows.Media.Brush)FindResource("ActiveCardBgBrush");
        var normalFg = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");

        PanelExactMinutes.Visibility = _exactModeVisible ? Visibility.Visible : Visibility.Collapsed;
        BtnToggleExact.Background = _exactModeVisible ? activeBg : activeBtnBg;
        BtnToggleExact.Foreground = _exactModeVisible ? System.Windows.Media.Brushes.White : normalFg;

        int sMinPart = StartMinutes % 60;
        BtnStartMin00.Background = sMinPart == 0 ? activeBg : normalBg;
        BtnStartMin00.Foreground = sMinPart == 0 ? System.Windows.Media.Brushes.White : normalFg;
        BtnStartMin30.Background = sMinPart == 30 ? activeBg : normalBg;
        BtnStartMin30.Foreground = sMinPart == 30 ? System.Windows.Media.Brushes.White : normalFg;

        int eMinPart = EndMinutes % 60;
        BtnEndMin00.Background = eMinPart == 0 ? activeBg : normalBg;
        BtnEndMin00.Foreground = eMinPart == 0 ? System.Windows.Media.Brushes.White : normalFg;
        BtnEndMin30.Background = eMinPart == 30 ? activeBg : normalBg;
        BtnEndMin30.Foreground = eMinPart == 30 ? System.Windows.Media.Brushes.White : normalFg;

        int dur = EndMinutes - StartMinutes;
        foreach (var child in DurationPillsGrid.Children)
        {
            if (child is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int pillDur))
            {
                bool match = dur == pillDur;
                b.Background = match ? activeBg : activeBtnBg;
                b.Foreground = match ? System.Windows.Media.Brushes.White : normalFg;
            }
        }
    }

    public void CommitTypedValues()
    {
        if (!_exactModeVisible)
        {
            return;
        }

        int sh = ParseBoxValue(TxtStartH.Text, StartMinutes / 60, 0, 23);
        int sm = ParseBoxValue(TxtStartM.Text, StartMinutes % 60, 0, 59);
        int eh = ParseBoxValue(TxtEndH.Text, EndMinutes / 60, 0, 23);
        int em = ParseBoxValue(TxtEndM.Text, EndMinutes % 60, 0, 59);

        int newStart = Math.Clamp(sh * 60 + sm, 0, 1438);
        int newEnd = eh * 60 + em;
        if (newEnd <= newStart)
        {
            int prevDur = Math.Max(5, EndMinutes - StartMinutes);
            newEnd = Math.Min(1439, newStart + prevDur);
        }

        SetRangeInternal(newStart, newEnd, raiseEvent: true);
    }

    private static int ParseBoxValue(string? raw, int fallback, int min, int max)
    {
        if (int.TryParse((raw ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            return Math.Clamp(v, min, max);
        }
        return fallback;
    }

    private void NudgeStart(int deltaMinutes, bool forceShiftEnd = false)
    {
        CommitTypedValues();
        int duration = Math.Max(1, EndMinutes - StartMinutes);
        bool shiftEnd = forceShiftEnd || ChkShiftEndWithStart.IsChecked == true;

        if (shiftEnd)
        {
            int maxStart = Math.Max(0, 1439 - duration);
            int newStart = Math.Clamp(StartMinutes + deltaMinutes, 0, maxStart);
            int newEnd = Math.Clamp(newStart + duration, newStart + 1, 1439);
            SetRangeInternal(newStart, newEnd, raiseEvent: true);
        }
        else
        {
            int newStart = Math.Clamp(StartMinutes + deltaMinutes, 0, Math.Max(0, EndMinutes - 1));
            SetRangeInternal(newStart, EndMinutes, raiseEvent: true);
        }
    }

    private void NudgeEnd(int deltaMinutes)
    {
        CommitTypedValues();
        int newEnd = Math.Clamp(EndMinutes + deltaMinutes, StartMinutes + 1, 1439);
        SetRangeInternal(StartMinutes, newEnd, raiseEvent: true);
    }

    private void SetStartMinutePart(int targetMinPart)
    {
        int newStart = (StartMinutes / 60) * 60 + targetMinPart;
        int duration = Math.Max(15, EndMinutes - StartMinutes);
        int maxStart = Math.Max(0, 1439 - duration);
        newStart = Math.Clamp(newStart, 0, maxStart);
        int newEnd = ChkShiftEndWithStart.IsChecked == true
            ? Math.Clamp(newStart + duration, newStart + 1, 1439)
            : Math.Max(EndMinutes, newStart + 15);
        SetRangeInternal(newStart, newEnd, raiseEvent: true);
    }

    private void SetEndMinutePart(int targetMinPart)
    {
        int newEnd = (EndMinutes / 60) * 60 + targetMinPart;
        if (newEnd <= StartMinutes)
        {
            newEnd = Math.Min(1439, newEnd + 60);
        }
        newEnd = Math.Clamp(newEnd, StartMinutes + 1, 1439);
        SetRangeInternal(StartMinutes, newEnd, raiseEvent: true);
    }

    private void ToggleExactMode_Click(object sender, RoutedEventArgs e)
    {
        CommitTypedValues();
        _exactModeVisible = !_exactModeVisible;
        SyncVisualHighlights();
    }

    private void StartHalfMinus_Click(object sender, RoutedEventArgs e) => NudgeStart(-30, forceShiftEnd: true);
    private void StartHalfPlus_Click(object sender, RoutedEventArgs e) => NudgeStart(30, forceShiftEnd: true);
    private void StartSet00_Click(object sender, RoutedEventArgs e) => SetStartMinutePart(0);
    private void StartSet30_Click(object sender, RoutedEventArgs e) => SetStartMinutePart(30);

    private void EndHalfMinus_Click(object sender, RoutedEventArgs e) => NudgeEnd(-30);
    private void EndHalfPlus_Click(object sender, RoutedEventArgs e) => NudgeEnd(30);
    private void EndSet00_Click(object sender, RoutedEventArgs e) => SetEndMinutePart(0);
    private void EndSet30_Click(object sender, RoutedEventArgs e) => SetEndMinutePart(30);

    private void DurationPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int durMin))
        {
            int newEnd = Math.Clamp(StartMinutes + durMin, StartMinutes + 1, 1439);
            SetRangeInternal(StartMinutes, newEnd, raiseEvent: true);
        }
    }

    private void StartPreview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeStart(e.Delta > 0 ? 30 : -30, forceShiftEnd: true);
        e.Handled = true;
    }

    private void EndPreview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeEnd(e.Delta > 0 ? 30 : -30);
        e.Handled = true;
    }

    private void TimeBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        CommitTypedValues();
    }

    private void NudgeStart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int delta))
        {
            NudgeStart(delta);
        }
    }

    private void NudgeEnd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int delta))
        {
            NudgeEnd(delta);
        }
    }

    private void StartHour_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeStart(e.Delta > 0 ? 60 : -60);
        e.Handled = true;
    }

    private void StartMin_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeStart(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void EndHour_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeEnd(e.Delta > 0 ? 60 : -60);
        e.Handled = true;
    }

    private void EndMin_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        NudgeEnd(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }
}

using System.Globalization;
using WeekPulse.Models;

namespace WeekPulse.Services;

public static class RecurrenceService
{
    public static int ToMondayZeroWeekday(DayOfWeek dayOfWeek) => ((int)dayOfWeek + 6) % 7;

    public static DateOnly MondayOfWeek(DateOnly date)
    {
        int offset = ToMondayZeroWeekday(date.DayOfWeek);
        return date.AddDays(-offset);
    }

    public static string GetWeekParity(DateOnly date, DateOnly anchorMonday, bool anchorIsEven)
    {
        DateOnly targetMon = MondayOfWeek(date);
        DateOnly normAnchor = MondayOfWeek(anchorMonday);
        int deltaDays = targetMon.DayNumber - normAnchor.DayNumber;
        int deltaWeeks = deltaDays / 7;
        bool isEven = Math.Abs(deltaWeeks) % 2 == 0 ? anchorIsEven : !anchorIsEven;
        return isEven ? "even" : "odd";
    }

    public static bool ClassAppliesToDate(ClassScheduleItem item, DateOnly date, string parity)
    {
        if (!item.IsEnabled)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(item.ExactDateIso))
        {
            return string.Equals(
                item.ExactDateIso,
                date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                StringComparison.Ordinal
            );
        }

        if (!string.IsNullOrWhiteSpace(item.ShiftAnchorIso) &&
            DateOnly.TryParseExact(item.ShiftAnchorIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var anchor))
        {
            int work = Math.Max(1, item.ShiftWorkDays);
            int off = Math.Max(1, item.ShiftOffDays);
            int cycle = work + off;
            int delta = date.DayNumber - anchor.DayNumber;
            int pos = ((delta % cycle) + cycle) % cycle;
            return pos < work;
        }

        int targetWd = ToMondayZeroWeekday(date.DayOfWeek);
        if (item.DayOfWeek != targetWd)
        {
            return false;
        }

        return item.ParityRule == "all" || string.Equals(item.ParityRule, parity, StringComparison.OrdinalIgnoreCase);
    }

    public static int GetCurrentSlotIndex(TimeOnly now)
    {
        foreach (var slot in ScheduleDefaults.TimeSlots)
        {
            var start = TimeOnly.ParseExact(slot.Start, "HH:mm", CultureInfo.InvariantCulture);
            var end = TimeOnly.ParseExact(slot.End, "HH:mm", CultureInfo.InvariantCulture);
            if (now >= start && now < end)
            {
                return slot.Index;
            }
        }
        return -1;
    }

    public static int GetNextSlotIndex(TimeOnly now)
    {
        foreach (var slot in ScheduleDefaults.TimeSlots)
        {
            var start = TimeOnly.ParseExact(slot.Start, "HH:mm", CultureInfo.InvariantCulture);
            if (start > now)
            {
                return slot.Index;
            }
        }
        return -1;
    }

    public static int GetSlotProgressPercent(TimeOnly now, int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= ScheduleDefaults.TimeSlots.Count)
        {
            return 0;
        }

        var slot = ScheduleDefaults.TimeSlots[slotIndex];
        var start = TimeOnly.ParseExact(slot.Start, "HH:mm", CultureInfo.InvariantCulture);
        var end = TimeOnly.ParseExact(slot.End, "HH:mm", CultureInfo.InvariantCulture);
        if (now <= start) return 0;
        if (now >= end) return 100;

        double total = (end - start).TotalMinutes;
        double elapsed = (now - start).TotalMinutes;
        return Math.Clamp((int)Math.Round(elapsed / Math.Max(1.0, total) * 100.0), 0, 100);
    }

    public static int GetMinutesRemaining(TimeOnly now, int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= ScheduleDefaults.TimeSlots.Count)
        {
            return 0;
        }

        var end = TimeOnly.ParseExact(ScheduleDefaults.TimeSlots[slotIndex].End, "HH:mm", CultureInfo.InvariantCulture);
        return Math.Max(0, (int)Math.Ceiling((end - now).TotalMinutes));
    }

    public static int ToMinutes(TimeOnly t) => t.Hour * 60 + t.Minute;

    public static int ToMinutes(int hour, int minute) =>
        Math.Clamp(hour, 0, 23) * 60 + Math.Clamp(minute, 0, 59);

    public static string FormatMinutes(int totalMinutes)
    {
        int clamped = Math.Clamp(totalMinutes, 0, 1439);
        int hh = clamped / 60;
        int mm = clamped % 60;
        return $"{hh:00}:{mm:00}";
    }

    public static string FormatTimeRange(int startMinutes, int endMinutes) =>
        $"{FormatMinutes(startMinutes)}–{FormatMinutes(endMinutes)}";

    public static (int StartMin, int EndMin) GetSlotDefaultMinutes(int slotIndex)
    {
        int clamped = Math.Clamp(slotIndex, 0, ScheduleDefaults.TimeSlots.Count - 1);
        var slot = ScheduleDefaults.TimeSlots[clamped];
        var start = TimeOnly.ParseExact(slot.Start, "HH:mm", CultureInfo.InvariantCulture);
        var end = TimeOnly.ParseExact(slot.End, "HH:mm", CultureInfo.InvariantCulture);
        return (ToMinutes(start), ToMinutes(end));
    }

    public static int MapTimeToSlotIndex(int hour, int minute) =>
        MapTimeToSlotIndex(ToMinutes(hour, minute));

    public static int MapTimeToSlotIndex(int startMinutes)
    {
        int clamped = Math.Clamp(startMinutes, 0, 1439);
        for (int i = 0; i < ScheduleDefaults.TimeSlots.Count - 1; i++)
        {
            var end = TimeOnly.ParseExact(ScheduleDefaults.TimeSlots[i].End, "HH:mm", CultureInfo.InvariantCulture);
            if (clamped < ToMinutes(end))
            {
                return i;
            }
        }
        return ScheduleDefaults.TimeSlots.Count - 1;
    }

    public static bool TryParseTimeLabel(string? timeLabel, out int startMinutes, out int endMinutes)
    {
        startMinutes = 0;
        endMinutes = 0;
        if (string.IsNullOrWhiteSpace(timeLabel))
        {
            return false;
        }

        string[] parts = timeLabel.Split(['–', '-', '—'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        if (TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var s) &&
            TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e))
        {
            int sMin = ToMinutes(s);
            int eMin = ToMinutes(e);
            if (eMin > sMin)
            {
                startMinutes = sMin;
                endMinutes = eMin;
                return true;
            }
        }

        return false;
    }

    public static (int StartMin, int EndMin) GetEffectiveRange(SlotTask task)
    {
        if (task.StartMinutes.HasValue && task.EndMinutes.HasValue && task.EndMinutes.Value > task.StartMinutes.Value)
        {
            return (Math.Clamp(task.StartMinutes.Value, 0, 1438), Math.Clamp(task.EndMinutes.Value, 1, 1439));
        }
        if (task.StartMinutes.HasValue)
        {
            int s = Math.Clamp(task.StartMinutes.Value, 0, 1438);
            return (s, Math.Min(1439, s + 60));
        }
        return GetSlotDefaultMinutes(task.SlotIndex);
    }

    public static (int StartMin, int EndMin) GetEffectiveRange(ClassScheduleItem item)
    {
        if (item.StartMinutes.HasValue && item.EndMinutes.HasValue && item.EndMinutes.Value > item.StartMinutes.Value)
        {
            return (Math.Clamp(item.StartMinutes.Value, 0, 1438), Math.Clamp(item.EndMinutes.Value, 1, 1439));
        }
        if (TryParseTimeLabel(item.TimeLabel, out int s, out int e))
        {
            return (s, e);
        }
        return GetSlotDefaultMinutes(item.SlotIndex);
    }

    public static int GetRangeProgressPercent(int nowMin, int startMin, int endMin)
    {
        if (nowMin <= startMin) return 0;
        if (nowMin >= endMin) return 100;
        double total = Math.Max(1.0, endMin - startMin);
        return Math.Clamp((int)Math.Round((nowMin - startMin) / total * 100.0), 0, 100);
    }

    public static int GetRangeMinutesRemaining(int nowMin, int endMin) =>
        Math.Max(0, endMin - nowMin);

    public static string FormatDurationRu(int durationMinutes)
    {
        int d = Math.Max(1, durationMinutes);
        int hours = d / 60;
        int mins = d % 60;
        if (hours == 0) return $"{mins} мин";
        if (mins == 0) return $"{hours} ч";
        return $"{hours} ч {mins} мин";
    }

    public static int SnapToHalfHour(int minutes, int minValue = 0, int maxValue = 23 * 60 + 30)
    {
        int snapped = (int)Math.Round(minutes / 30.0, MidpointRounding.AwayFromZero) * 30;
        return Math.Clamp(snapped, minValue, maxValue);
    }

    public sealed record OverlapPlacement(int ColumnIndex, int ColumnCount);

    public static IReadOnlyList<OverlapPlacement> AssignOverlapColumns(IReadOnlyList<(int StartMin, int EndMin)> items)
    {
        int n = items.Count;
        var result = new OverlapPlacement[n];
        if (n == 0) return result;

        var sorted = Enumerable.Range(0, n)
            .OrderBy(i => items[i].StartMin)
            .ThenBy(i => items[i].EndMin)
            .ToList();

        int clusterStart = 0;
        while (clusterStart < sorted.Count)
        {
            int clusterEndIdx = clusterStart;
            int clusterMaxEnd = Math.Max(items[sorted[clusterStart]].EndMin, items[sorted[clusterStart]].StartMin + 15);

            while (clusterEndIdx + 1 < sorted.Count)
            {
                int nextOrigIdx = sorted[clusterEndIdx + 1];
                if (items[nextOrigIdx].StartMin >= clusterMaxEnd)
                {
                    break;
                }
                clusterEndIdx++;
                int nextEnd = Math.Max(items[nextOrigIdx].EndMin, items[nextOrigIdx].StartMin + 15);
                if (nextEnd > clusterMaxEnd) clusterMaxEnd = nextEnd;
            }

            var laneEnds = new List<int>();
            var assignedLanes = new List<(int OrigIdx, int Lane)>();

            for (int k = clusterStart; k <= clusterEndIdx; k++)
            {
                int origIdx = sorted[k];
                var (s, e) = items[origIdx];
                int effectiveEnd = Math.Max(e, s + 15);

                int lane = -1;
                for (int l = 0; l < laneEnds.Count; l++)
                {
                    if (laneEnds[l] <= s)
                    {
                        lane = l;
                        laneEnds[l] = effectiveEnd;
                        break;
                    }
                }
                if (lane < 0)
                {
                    lane = laneEnds.Count;
                    laneEnds.Add(effectiveEnd);
                }
                assignedLanes.Add((origIdx, lane));
            }

            int totalCols = Math.Max(1, laneEnds.Count);
            foreach (var (origIdx, lane) in assignedLanes)
            {
                result[origIdx] = new OverlapPlacement(lane, totalCols);
            }

            clusterStart = clusterEndIdx + 1;
        }

        return result;
    }
}

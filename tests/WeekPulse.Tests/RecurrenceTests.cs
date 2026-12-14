using WeekPulse.Models;
using WeekPulse.Services;
using Xunit;

namespace WeekPulse.Tests;

public sealed class RecurrenceTests
{
    [Fact]
    public void WeekParity_AlternatesCorrectlyAcrossWeeks()
    {
        var anchor = new DateOnly(2026, 12, 7); // Monday
        Assert.Equal("even", RecurrenceService.GetWeekParity(new DateOnly(2026, 12, 7), anchor, true));
        Assert.Equal("even", RecurrenceService.GetWeekParity(new DateOnly(2026, 12, 13), anchor, true));
        Assert.Equal("odd", RecurrenceService.GetWeekParity(new DateOnly(2026, 12, 14), anchor, true));
        Assert.Equal("even", RecurrenceService.GetWeekParity(new DateOnly(2026, 12, 21), anchor, true));
        Assert.Equal("odd", RecurrenceService.GetWeekParity(new DateOnly(2026, 11, 30), anchor, true));
        Assert.Equal("odd", RecurrenceService.GetWeekParity(new DateOnly(2026, 12, 7), anchor, false));
    }

    [Fact]
    public void ClassAppliesToDate_RespectsParityAndShiftCycle()
    {
        var evenClass = new ClassScheduleItem
        {
            DayOfWeek = 0,
            SlotIndex = 3,
            ParityRule = "even",
            IsEnabled = true,
        };
        Assert.True(RecurrenceService.ClassAppliesToDate(evenClass, new DateOnly(2026, 12, 7), "even"));
        Assert.False(RecurrenceService.ClassAppliesToDate(evenClass, new DateOnly(2026, 12, 7), "odd"));

        var shiftItem = new ClassScheduleItem
        {
            ShiftAnchorIso = "2026-12-07",
            ShiftWorkDays = 2,
            ShiftOffDays = 2,
            IsEnabled = true,
        };
        Assert.True(RecurrenceService.ClassAppliesToDate(shiftItem, new DateOnly(2026, 12, 7), "even"));
        Assert.True(RecurrenceService.ClassAppliesToDate(shiftItem, new DateOnly(2026, 12, 8), "even"));
        Assert.False(RecurrenceService.ClassAppliesToDate(shiftItem, new DateOnly(2026, 12, 9), "even"));
        Assert.False(RecurrenceService.ClassAppliesToDate(shiftItem, new DateOnly(2026, 12, 10), "even"));
        Assert.True(RecurrenceService.ClassAppliesToDate(shiftItem, new DateOnly(2026, 12, 11), "even"));
    }

    [Fact]
    public void SlotDetectionAndProgressWorkCorrectly()
    {
        Assert.Equal(3, RecurrenceService.GetCurrentSlotIndex(new TimeOnly(15, 17)));
        Assert.Equal(-1, RecurrenceService.GetCurrentSlotIndex(new TimeOnly(16, 15)));
        Assert.Equal(4, RecurrenceService.GetNextSlotIndex(new TimeOnly(16, 15)));

        int pct = RecurrenceService.GetSlotProgressPercent(new TimeOnly(15, 22), 3);
        Assert.InRange(pct, 40, 60);
    }

    [Fact]
    public void MinutePrecisionRangeHelpersWorkCorrectly()
    {
        Assert.Equal(0, RecurrenceService.MapTimeToSlotIndex(7, 15));
        Assert.Equal(0, RecurrenceService.MapTimeToSlotIndex(8, 30));
        Assert.Equal(0, RecurrenceService.MapTimeToSlotIndex(9, 59));
        Assert.Equal(1, RecurrenceService.MapTimeToSlotIndex(10, 25));
        Assert.Equal(3, RecurrenceService.MapTimeToSlotIndex(14, 35));
        Assert.Equal(4, RecurrenceService.MapTimeToSlotIndex(16, 10));
        Assert.Equal(4, RecurrenceService.MapTimeToSlotIndex(16, 30));
        Assert.Equal(6, RecurrenceService.MapTimeToSlotIndex(20, 20));
        Assert.Equal(6, RecurrenceService.MapTimeToSlotIndex(23, 10));

        var customTask = new SlotTask { SlotIndex = 3, StartMinutes = 14 * 60 + 17, EndMinutes = 15 * 60 + 42 };
        Assert.Equal((857, 942), RecurrenceService.GetEffectiveRange(customTask));

        var labeledClass = new ClassScheduleItem { SlotIndex = 1, TimeLabel = "10:15–11:50" };
        Assert.Equal((615, 710), RecurrenceService.GetEffectiveRange(labeledClass));

        Assert.Equal("14:17–15:42", RecurrenceService.FormatTimeRange(857, 942));
        Assert.Equal("1 ч 25 мин", RecurrenceService.FormatDurationRu(85));
        Assert.Equal("45 мин", RecurrenceService.FormatDurationRu(45));
        Assert.Equal("2 ч", RecurrenceService.FormatDurationRu(120));

        Assert.Equal(50, RecurrenceService.GetRangeProgressPercent(650, 600, 700));
        Assert.Equal(50, RecurrenceService.GetRangeMinutesRemaining(650, 700));
    }

    [Fact]
    public void HalfHourSnapAndOverlapLayoutWorkCorrectly()
    {
        Assert.Equal(14 * 60, RecurrenceService.SnapToHalfHour(14 * 60 + 12));
        Assert.Equal(14 * 60 + 30, RecurrenceService.SnapToHalfHour(14 * 60 + 17));
        Assert.Equal(15 * 60, RecurrenceService.SnapToHalfHour(14 * 60 + 46));
        Assert.Equal(0, RecurrenceService.SnapToHalfHour(-15));

        var layout = RecurrenceService.AssignOverlapColumns(
        [
            (8 * 60 + 30, 10 * 60 + 5),   // solo
            (12 * 60 + 40, 14 * 60 + 15), // overlap cluster 1
            (12 * 60 + 40, 14 * 60 + 15), // overlap cluster 1
            (16 * 60 + 30, 18 * 60 + 5),  // solo
        ]);

        Assert.Equal(4, layout.Count);
        Assert.Equal(new RecurrenceService.OverlapPlacement(0, 1), layout[0]);
        Assert.Equal(new RecurrenceService.OverlapPlacement(0, 2), layout[1]);
        Assert.Equal(new RecurrenceService.OverlapPlacement(1, 2), layout[2]);
        Assert.Equal(new RecurrenceService.OverlapPlacement(0, 1), layout[3]);
    }
}

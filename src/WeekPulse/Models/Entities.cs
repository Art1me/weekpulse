namespace WeekPulse.Models;

public sealed record TimeSlotDef(int Index, string Start, string End)
{
    public string DisplayRange => $"{Start} – {End}";
}

public static class ScheduleDefaults
{
    public static readonly IReadOnlyList<TimeSlotDef> TimeSlots =
    [
        new(0, "08:30", "10:05"),
        new(1, "10:25", "12:00"),
        new(2, "12:40", "14:15"),
        new(3, "14:35", "16:10"),
        new(4, "16:30", "18:05"),
        new(5, "18:25", "20:00"),
        new(6, "20:20", "21:55"),
    ];

    public static readonly string[] DayShorts = ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"];
    public static readonly string[] DayFulls =
    [
        "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"
    ];

    public static readonly string[] StickerNames =
    [
        "mint", "butter", "sky", "orchid", "coral", "lavender"
    ];

    public const string DefaultTpuScheduleUrl = "";
}

public sealed class Board
{
    public long Id { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string GroupKind { get; set; } = "study"; // study | work | life
    public string Sticker { get; set; } = "mint";
    public int SortOrder { get; set; }
    public List<BoardTask> Items { get; set; } = [];
}

public sealed class BoardTask
{
    public long Id { get; set; }
    public long BoardId { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string DueLabel { get; set; } = string.Empty;
    public bool IsUrgent { get; set; }
    public bool IsDone { get; set; }
    public int SortOrder { get; set; }
}

public sealed class WeekFocusItem
{
    public long Id { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public string WeekStartIso { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsUrgent { get; set; }
    public bool IsDone { get; set; }
    public int SortOrder { get; set; }
}

public sealed class ClassScheduleItem
{
    public long Id { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public int DayOfWeek { get; set; } // 0=Mon .. 6=Sun
    public int SlotIndex { get; set; } // 0..6
    public string Title { get; set; } = string.Empty;
    public string Room { get; set; } = string.Empty;
    public string Sticker { get; set; } = "mint";
    public string ParityRule { get; set; } = "all"; // all | even | odd
    public string? ShiftAnchorIso { get; set; }
    public int ShiftWorkDays { get; set; } = 2;
    public int ShiftOffDays { get; set; } = 2;
    public bool IsEnabled { get; set; } = true;
    public string? ExactDateIso { get; set; }
    public string Source { get; set; } = "manual"; // manual | seed | tpu
    public string Teacher { get; set; } = string.Empty;
    public string TimeLabel { get; set; } = string.Empty;
    public int? StartMinutes { get; set; }
    public int? EndMinutes { get; set; }
}

public sealed class SlotTask
{
    public long Id { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
    public string DateIso { get; set; } = string.Empty;
    public int SlotIndex { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Sticker { get; set; } = "butter";
    public bool IsUrgent { get; set; }
    public bool IsDone { get; set; }
    public int? StartMinutes { get; set; }
    public int? EndMinutes { get; set; }
}

public sealed class AppPrefs
{
    public string Theme { get; set; } = "light"; // light | dark
    public double GlassOpacity { get; set; } = 0.86;
    public string ParityAnchorMondayIso { get; set; } = "2026-12-07";
    public bool ParityAnchorIsEven { get; set; } = true;
    public bool ShowSunday { get; set; } = true;
    public string WindowMode { get; set; } = "widget"; // widget | full
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public bool AlwaysOnTop { get; set; }
    public string TpuScheduleUrl { get; set; } = ScheduleDefaults.DefaultTpuScheduleUrl;
    public string TpuLastSyncIso { get; set; } = string.Empty;
    public int? TpuSchoolId { get; set; }
    public string TpuSchoolName { get; set; } = string.Empty;
    public string TpuGroupName { get; set; } = string.Empty;
}

public sealed class TaskAttachment
{
    public long Id { get; set; }
    public string OwnerKind { get; set; } = string.Empty; // board_task | slot_task | class_item | week_focus
    public long OwnerId { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string AddedIso { get; set; } = string.Empty;
}

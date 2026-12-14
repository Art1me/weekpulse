using System.Text.Json.Serialization;

namespace WeekPulse.Models;

public sealed class SyncConfig
{
    public const string DefaultServerUrl = "http://192.168.31.217:8443";

    public string ServerUrl { get; set; } = DefaultServerUrl;
    public string Username { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public long Cursor { get; set; }
    public string LastSyncIso { get; set; } = string.Empty;
    public bool AuthPromptSeen { get; set; }

    public bool IsSignedIn => !string.IsNullOrWhiteSpace(Token);
}

public sealed class SyncBoardDto
{
    [JsonPropertyName("sync_id")]
    public string SyncId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("group_kind")]
    public string GroupKind { get; set; } = "study";

    [JsonPropertyName("sticker")]
    public string Sticker { get; set; } = "mint";

    [JsonPropertyName("sort_order")]
    public int SortOrder { get; set; }

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; set; }
}

public sealed class SyncBoardTaskDto
{
    [JsonPropertyName("sync_id")]
    public string SyncId { get; set; } = string.Empty;

    [JsonPropertyName("board_sync_id")]
    public string BoardSyncId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("due_label")]
    public string DueLabel { get; set; } = string.Empty;

    [JsonPropertyName("is_urgent")]
    public bool IsUrgent { get; set; }

    [JsonPropertyName("is_done")]
    public bool IsDone { get; set; }

    [JsonPropertyName("sort_order")]
    public int SortOrder { get; set; }

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; set; }
}

public sealed class SyncWeekFocusDto
{
    [JsonPropertyName("sync_id")]
    public string SyncId { get; set; } = string.Empty;

    [JsonPropertyName("week_start_iso")]
    public string WeekStartIso { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("is_urgent")]
    public bool IsUrgent { get; set; }

    [JsonPropertyName("is_done")]
    public bool IsDone { get; set; }

    [JsonPropertyName("sort_order")]
    public int SortOrder { get; set; }

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; set; }
}

public sealed class SyncSlotTaskDto
{
    [JsonPropertyName("sync_id")]
    public string SyncId { get; set; } = string.Empty;

    [JsonPropertyName("date_iso")]
    public string DateIso { get; set; } = string.Empty;

    [JsonPropertyName("slot_index")]
    public int SlotIndex { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("sticker")]
    public string Sticker { get; set; } = "butter";

    [JsonPropertyName("is_urgent")]
    public bool IsUrgent { get; set; }

    [JsonPropertyName("is_done")]
    public bool IsDone { get; set; }

    [JsonPropertyName("start_minutes")]
    public int? StartMinutes { get; set; }

    [JsonPropertyName("end_minutes")]
    public int? EndMinutes { get; set; }

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; set; }
}

public sealed class SyncClassDto
{
    [JsonPropertyName("sync_id")]
    public string SyncId { get; set; } = string.Empty;

    [JsonPropertyName("day_of_week")]
    public int DayOfWeek { get; set; }

    [JsonPropertyName("slot_index")]
    public int SlotIndex { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("room")]
    public string Room { get; set; } = string.Empty;

    [JsonPropertyName("sticker")]
    public string Sticker { get; set; } = "mint";

    [JsonPropertyName("parity_rule")]
    public string ParityRule { get; set; } = "all";

    [JsonPropertyName("shift_anchor_iso")]
    public string? ShiftAnchorIso { get; set; }

    [JsonPropertyName("shift_work_days")]
    public int ShiftWorkDays { get; set; } = 2;

    [JsonPropertyName("shift_off_days")]
    public int ShiftOffDays { get; set; } = 2;

    [JsonPropertyName("is_enabled")]
    public bool IsEnabled { get; set; } = true;

    [JsonPropertyName("exact_date_iso")]
    public string? ExactDateIso { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = "manual";

    [JsonPropertyName("teacher")]
    public string Teacher { get; set; } = string.Empty;

    [JsonPropertyName("time_label")]
    public string TimeLabel { get; set; } = string.Empty;

    [JsonPropertyName("start_minutes")]
    public int? StartMinutes { get; set; }

    [JsonPropertyName("end_minutes")]
    public int? EndMinutes { get; set; }

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("is_deleted")]
    public bool IsDeleted { get; set; }
}

public sealed class SyncChangesDto
{
    [JsonPropertyName("boards")]
    public List<SyncBoardDto> Boards { get; set; } = [];

    [JsonPropertyName("board_tasks")]
    public List<SyncBoardTaskDto> BoardTasks { get; set; } = [];

    [JsonPropertyName("week_focus")]
    public List<SyncWeekFocusDto> WeekFocus { get; set; } = [];

    [JsonPropertyName("slot_tasks")]
    public List<SyncSlotTaskDto> SlotTasks { get; set; } = [];

    [JsonPropertyName("class_schedule")]
    public List<SyncClassDto> ClassSchedule { get; set; } = [];
}

public sealed class SyncRequestDto
{
    [JsonPropertyName("since_ver")]
    public long SinceVer { get; set; }

    [JsonPropertyName("changes")]
    public SyncChangesDto Changes { get; set; } = new();
}

public sealed class SyncResponseDto
{
    [JsonPropertyName("new_cursor")]
    public long NewCursor { get; set; }

    [JsonPropertyName("changes")]
    public SyncChangesDto Changes { get; set; } = new();
}

public sealed class SyncAuthRequestDto
{
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;
}

public sealed class SyncAuthResponseDto
{
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;
}

public sealed record SyncResult(bool ChangedLocalData, long NewCursor, string SyncedAtIso);

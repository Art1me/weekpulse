using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using Xunit;

namespace WeekPulse.Tests;

public sealed class SyncTests : IDisposable
{
    private readonly string _tempDir;

    public SyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WeekPulse_SyncTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void InitializeAndSeed_MigratesPreExistingRowsAndBackfillsSyncIds()
    {
        string dbPath = Path.Combine(_tempDir, "legacy.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE boards (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, group_kind TEXT NOT NULL DEFAULT 'study', sticker TEXT NOT NULL DEFAULT 'mint', sort_order INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE board_tasks (id INTEGER PRIMARY KEY AUTOINCREMENT, board_id INTEGER NOT NULL REFERENCES boards(id) ON DELETE CASCADE, title TEXT NOT NULL, due_label TEXT NOT NULL DEFAULT '', is_urgent INTEGER NOT NULL DEFAULT 0, is_done INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE week_focus (id INTEGER PRIMARY KEY AUTOINCREMENT, week_start_iso TEXT NOT NULL, title TEXT NOT NULL, is_urgent INTEGER NOT NULL DEFAULT 0, is_done INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE class_schedule (id INTEGER PRIMARY KEY AUTOINCREMENT, day_of_week INTEGER NOT NULL, slot_index INTEGER NOT NULL, title TEXT NOT NULL, room TEXT NOT NULL DEFAULT '', sticker TEXT NOT NULL DEFAULT 'mint', parity_rule TEXT NOT NULL DEFAULT 'all', shift_anchor_iso TEXT NULL, shift_work_days INTEGER NOT NULL DEFAULT 2, shift_off_days INTEGER NOT NULL DEFAULT 2, is_enabled INTEGER NOT NULL DEFAULT 1);
                CREATE TABLE slot_tasks (id INTEGER PRIMARY KEY AUTOINCREMENT, date_iso TEXT NOT NULL, slot_index INTEGER NOT NULL, title TEXT NOT NULL, sticker TEXT NOT NULL DEFAULT 'butter', is_urgent INTEGER NOT NULL DEFAULT 0, is_done INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE app_prefs (id INTEGER PRIMARY KEY CHECK (id = 1), theme TEXT NOT NULL DEFAULT 'light', glass_opacity REAL NOT NULL DEFAULT 0.86, parity_anchor_monday_iso TEXT NOT NULL, parity_anchor_is_even INTEGER NOT NULL DEFAULT 1, show_sunday INTEGER NOT NULL DEFAULT 1, window_mode TEXT NOT NULL DEFAULT 'widget', widget_left REAL NULL, widget_top REAL NULL, always_on_top INTEGER NOT NULL DEFAULT 0);
                INSERT INTO app_prefs (id, parity_anchor_monday_iso) VALUES (1, '2026-12-14');
                INSERT INTO boards (title, group_kind, sticker, sort_order) VALUES ('Мои пары', 'study', 'mint', 1), ('Работа', 'work', 'coral', 2);
                INSERT INTO board_tasks (board_id, title) VALUES (1, 'Лаба 1'), (2, 'Созвон');
                INSERT INTO week_focus (week_start_iso, title) VALUES ('2026-12-14', 'Сдать отчёт');
                INSERT INTO class_schedule (day_of_week, slot_index, title) VALUES (0, 0, 'Математика');
                INSERT INTO slot_tasks (date_iso, slot_index, title) VALUES ('2026-12-14', 0, 'Повторить билеты');
                """;
            cmd.ExecuteNonQuery();
        }

        var db = new WeekPulseDb(dbPath);
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));

        SyncChangesDto pending = db.ExportPendingSyncChanges();
        Assert.Equal(2, pending.Boards.Count);
        Assert.Equal(2, pending.BoardTasks.Count);
        Assert.Single(pending.WeekFocus);
        Assert.Single(pending.ClassSchedule);
        Assert.Single(pending.SlotTasks);
        Assert.All(pending.Boards, b => Assert.False(string.IsNullOrWhiteSpace(b.SyncId)));
        Assert.All(pending.BoardTasks, bt => Assert.False(string.IsNullOrWhiteSpace(bt.BoardSyncId)));
    }

    [Fact]
    public void Deletes_Restore_ReplaceTpu_And_ClearAll_TrackTombstones()
    {
        var db = new WeekPulseDb(Path.Combine(_tempDir, "tombstones.db"));
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));

        Board board = db.CreateBoard("Проект", "work", "sky");
        BoardTask bt = db.AddBoardTask(board.Id, "Собрать релиз");
        string originalBtSyncId = bt.SyncId;

        db.DeleteBoardTask(bt.Id);
        SyncChangesDto afterDelete = db.ExportPendingSyncChanges();
        SyncBoardTaskDto tomb = Assert.Single(afterDelete.BoardTasks, x => x.SyncId == originalBtSyncId);
        Assert.True(tomb.IsDeleted);
        Assert.Equal(board.SyncId, tomb.BoardSyncId);

        BoardTask restored = db.RestoreBoardTask(bt);
        Assert.Equal(originalBtSyncId, restored.SyncId);
        SyncChangesDto afterRestore = db.ExportPendingSyncChanges();
        SyncBoardTaskDto alive = Assert.Single(afterRestore.BoardTasks, x => x.SyncId == originalBtSyncId);
        Assert.False(alive.IsDeleted);

        db.ReplaceTpuClasses(
            [new ClassScheduleItem { DayOfWeek = 1, SlotIndex = 2, Title = "Физика", Source = "tpu", ParityRule = "all" }],
            new DateOnly(2026, 12, 14),
            true,
            DateTime.Now.ToString("O"));
        SyncChangesDto afterTpu1 = db.ExportPendingSyncChanges();
        string oldTpuSyncId = Assert.Single(afterTpu1.ClassSchedule, x => x.Title == "Физика").SyncId;

        db.ReplaceTpuClasses([], new DateOnly(2026, 12, 14), true, DateTime.Now.ToString("O"), replaceAllTpu: true);
        SyncChangesDto afterTpu2 = db.ExportPendingSyncChanges();
        Assert.Contains(afterTpu2.ClassSchedule, x => x.SyncId == oldTpuSyncId && x.IsDeleted);

        db.ClearAllUserData();
        SyncChangesDto afterClear = db.ExportPendingSyncChanges();
        Assert.All(afterClear.Boards, b => Assert.True(b.IsDeleted));
        Assert.All(afterClear.BoardTasks, t => Assert.True(t.IsDeleted));
    }

    [Fact]
    public void ApplySyncResponse_ClearsDirtyFlags_AndAppliesLwwRemoteEdits()
    {
        var db = new WeekPulseDb(Path.Combine(_tempDir, "lww.db"));
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));
        WeekFocusItem wf = db.AddWeekFocus("2026-12-14", "Локальная цель");

        int changeEvents = 0;
        db.LocalDataChanged += () => changeEvents++;

        SyncChangesDto pushed = db.ExportPendingSyncChanges();
        Assert.NotEmpty(pushed.WeekFocus);

        var response = new SyncResponseDto
        {
            NewCursor = 42,
            Changes = new SyncChangesDto
            {
                // Echo back wf with same timestamp (should not trigger extra change) + add newer remote focus item
                WeekFocus =
                [
                    new SyncWeekFocusDto
                    {
                        SyncId = wf.SyncId,
                        WeekStartIso = wf.WeekStartIso,
                        Title = wf.Title,
                        IsUrgent = false,
                        IsDone = false,
                        SortOrder = wf.SortOrder,
                        UpdatedAt = wf.UpdatedAt,
                        IsDeleted = false,
                    },
                    new SyncWeekFocusDto
                    {
                        SyncId = "remote-wf-1",
                        WeekStartIso = "2026-12-14",
                        Title = "С телефона",
                        IsUrgent = true,
                        IsDone = true,
                        SortOrder = 10,
                        UpdatedAt = "2099-01-01T00:00:00+00:00",
                        IsDeleted = false,
                    },
                ],
            },
        };

        SyncResult res = db.ApplySyncResponse(pushed, response);
        Assert.True(res.ChangedLocalData);
        Assert.Equal(42, res.NewCursor);
        Assert.Equal(0, changeEvents); // Remote sync application must NOT re-trigger auto-push

        SyncChangesDto pendingAfter = db.ExportPendingSyncChanges();
        Assert.Empty(pendingAfter.Boards);
        Assert.Empty(pendingAfter.WeekFocus);

        List<WeekFocusItem> items = db.GetWeekFocus("2026-12-14");
        Assert.Contains(items, i => i.SyncId == "remote-wf-1" && i.Title == "С телефона" && i.IsDone);

        // Stale remote timestamp must not overwrite newer local item
        SyncResult staleRes = db.ApplySyncResponse(
            new SyncChangesDto(),
            new SyncResponseDto
            {
                NewCursor = 43,
                Changes = new SyncChangesDto
                {
                    WeekFocus =
                    [
                        new SyncWeekFocusDto
                        {
                            SyncId = "remote-wf-1",
                            WeekStartIso = "2026-12-14",
                            Title = "Старое название",
                            UpdatedAt = "2020-01-01T00:00:00+00:00",
                            IsDeleted = false,
                        },
                    ],
                },
            });
        Assert.False(staleRes.ChangedLocalData);
        Assert.Equal("С телефона", Assert.Single(db.GetWeekFocus("2026-12-14"), i => i.SyncId == "remote-wf-1").Title);
    }

    [Fact]
    public async Task SyncService_RegisterSyncAndUnauthorizedSessionHandling()
    {
        var db = new WeekPulseDb(Path.Combine(_tempDir, "service.db"));
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));
        db.AddSlotTask("2026-12-14", 0, "ПК заметка");

        bool force401 = false;
        string? seenBearer = null;
        SyncRequestDto? seenRequest = null;

        var handler = new StubHttpHandler(async req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/weekpulse/auth/register")
            {
                return JsonResponse(HttpStatusCode.OK, new SyncAuthResponseDto { Username = "aruchimo", Token = "tok-123" });
            }

            if (req.RequestUri.AbsolutePath == "/api/weekpulse/sync")
            {
                seenBearer = req.Headers.Authorization?.Parameter;
                string raw = await req.Content!.ReadAsStringAsync();
                seenRequest = JsonSerializer.Deserialize<SyncRequestDto>(raw);
                if (force401)
                {
                    return JsonResponse(HttpStatusCode.Unauthorized, new { detail = "Expired" });
                }
                return JsonResponse(HttpStatusCode.OK, new SyncResponseDto
                {
                    NewCursor = 5,
                    Changes = new SyncChangesDto
                    {
                        SlotTasks =
                        [
                            new SyncSlotTaskDto
                            {
                                SyncId = "phone-slot-1",
                                DateIso = "2026-12-14",
                                SlotIndex = 1,
                                Title = "Заметка с телефона",
                                Sticker = "mint",
                                UpdatedAt = "2099-01-01T12:00:00+00:00",
                            },
                        ],
                    },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var svc = new SyncService(db, http);

        SyncConfig cfg = await svc.RegisterAsync("192.168.31.217:8443", "aruchimo", "pass123");
        Assert.Equal("http://192.168.31.217:8443", cfg.ServerUrl);
        Assert.Equal("tok-123", cfg.Token);

        SyncResult syncRes = await svc.SyncNowAsync();
        Assert.True(syncRes.ChangedLocalData);
        Assert.Equal("tok-123", seenBearer);
        Assert.NotNull(seenRequest);
        Assert.Contains(seenRequest!.Changes.SlotTasks, t => t.Title == "ПК заметка");
        Assert.Equal(5, db.GetSyncConfig().Cursor);
        Assert.Contains(db.GetSlotTasksInRange(new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 14)), t => t.Title == "Заметка с телефона");

        force401 = true;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SyncNowAsync());
        Assert.Contains("Сессия истекла", ex.Message);
        Assert.False(db.GetSyncConfig().IsSignedIn);
    }

    [Fact]
    public void AuthPromptSeen_DefaultsFalse_AndPersistsAfterMarkOrAuth()
    {
        string dbPath = Path.Combine(_tempDir, "auth_prompt.db");
        var db = new WeekPulseDb(dbPath);
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));

        SyncConfig initial = db.GetSyncConfig();
        Assert.False(initial.AuthPromptSeen);
        Assert.False(initial.IsSignedIn);

        db.MarkAuthPromptSeen("http://192.168.31.217:8443/");
        SyncConfig afterSkip = db.GetSyncConfig();
        Assert.True(afterSkip.AuthPromptSeen);
        Assert.Equal("http://192.168.31.217:8443", afterSkip.ServerUrl);
        Assert.False(afterSkip.IsSignedIn);
    }

    [Fact]
    public async Task SyncService_AuthSetsPromptSeen_AndLogoutPreservesIt()
    {
        var db = new WeekPulseDb(Path.Combine(_tempDir, "auth_seen_logout.db"));
        db.InitializeAndSeed(new DateOnly(2026, 12, 14));

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/weekpulse/auth/register")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new SyncAuthResponseDto { Username = "aruchimo", Token = "tok-xyz" }));
            }
            if (req.RequestUri.AbsolutePath == "/api/weekpulse/auth/logout")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { ok = true }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var http = new HttpClient(handler);
        var svc = new SyncService(db, http);

        SyncConfig signedIn = await svc.RegisterAsync("192.168.31.217:8443", "aruchimo", "pass123");
        Assert.True(signedIn.AuthPromptSeen);
        Assert.True(signedIn.IsSignedIn);
        Assert.True(db.GetSyncConfig().AuthPromptSeen);

        await svc.LogoutAsync();
        SyncConfig afterLogout = db.GetSyncConfig();
        Assert.False(afterLogout.IsSignedIn);
        Assert.True(afterLogout.AuthPromptSeen);
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode code, T payload) =>
        new(code)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}

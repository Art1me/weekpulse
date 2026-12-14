using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Data;

public sealed partial class WeekPulseDb
{
    private readonly string _connectionString;

    public WeekPulseDb(string dbPath)
    {
        string? dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ToString();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    public void InitializeAndSeed(DateOnly? referenceDate = null)
    {
        DateOnly today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        DateOnly weekMonday = RecurrenceService.MondayOfWeek(today);

        using var conn = OpenConnection();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS boards (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    title TEXT NOT NULL,
                    group_kind TEXT NOT NULL DEFAULT 'study',
                    sticker TEXT NOT NULL DEFAULT 'mint',
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS board_tasks (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    board_id INTEGER NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
                    title TEXT NOT NULL,
                    due_label TEXT NOT NULL DEFAULT '',
                    is_urgent INTEGER NOT NULL DEFAULT 0,
                    is_done INTEGER NOT NULL DEFAULT 0,
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS week_focus (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    week_start_iso TEXT NOT NULL,
                    title TEXT NOT NULL,
                    is_urgent INTEGER NOT NULL DEFAULT 0,
                    is_done INTEGER NOT NULL DEFAULT 0,
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS class_schedule (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    day_of_week INTEGER NOT NULL,
                    slot_index INTEGER NOT NULL,
                    title TEXT NOT NULL,
                    room TEXT NOT NULL DEFAULT '',
                    sticker TEXT NOT NULL DEFAULT 'mint',
                    parity_rule TEXT NOT NULL DEFAULT 'all',
                    shift_anchor_iso TEXT NULL,
                    shift_work_days INTEGER NOT NULL DEFAULT 2,
                    shift_off_days INTEGER NOT NULL DEFAULT 2,
                    is_enabled INTEGER NOT NULL DEFAULT 1,
                    exact_date_iso TEXT NULL,
                    source TEXT NOT NULL DEFAULT 'manual',
                    teacher TEXT NOT NULL DEFAULT '',
                    time_label TEXT NOT NULL DEFAULT '',
                    start_minutes INTEGER NULL,
                    end_minutes INTEGER NULL
                );
                CREATE TABLE IF NOT EXISTS slot_tasks (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    date_iso TEXT NOT NULL,
                    slot_index INTEGER NOT NULL,
                    title TEXT NOT NULL,
                    sticker TEXT NOT NULL DEFAULT 'butter',
                    is_urgent INTEGER NOT NULL DEFAULT 0,
                    is_done INTEGER NOT NULL DEFAULT 0,
                    start_minutes INTEGER NULL,
                    end_minutes INTEGER NULL
                );
                CREATE TABLE IF NOT EXISTS app_prefs (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    theme TEXT NOT NULL DEFAULT 'light',
                    glass_opacity REAL NOT NULL DEFAULT 0.86,
                    parity_anchor_monday_iso TEXT NOT NULL,
                    parity_anchor_is_even INTEGER NOT NULL DEFAULT 1,
                    show_sunday INTEGER NOT NULL DEFAULT 1,
                    window_mode TEXT NOT NULL DEFAULT 'widget',
                    widget_left REAL NULL,
                    widget_top REAL NULL,
                    always_on_top INTEGER NOT NULL DEFAULT 0,
                    tpu_schedule_url TEXT NOT NULL DEFAULT '',
                    tpu_last_sync_iso TEXT NOT NULL DEFAULT '',
                    tpu_school_id INTEGER NULL,
                    tpu_school_name TEXT NOT NULL DEFAULT '',
                    tpu_group_name TEXT NOT NULL DEFAULT ''
                );
                CREATE TABLE IF NOT EXISTS task_attachments (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    owner_kind TEXT NOT NULL,
                    owner_id INTEGER NOT NULL,
                    file_path TEXT NOT NULL,
                    display_name TEXT NOT NULL,
                    added_iso TEXT NOT NULL DEFAULT ''
                );
                CREATE INDEX IF NOT EXISTS idx_task_attachments_owner
                    ON task_attachments (owner_kind, owner_id);
                """;
            cmd.ExecuteNonQuery();
        }

        // Idempotent column migrations for existing databases
        EnsureColumnExists(conn, "class_schedule", "exact_date_iso", "TEXT NULL");
        EnsureColumnExists(conn, "class_schedule", "source", "TEXT NOT NULL DEFAULT 'manual'");
        EnsureColumnExists(conn, "class_schedule", "teacher", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "class_schedule", "time_label", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "class_schedule", "start_minutes", "INTEGER NULL");
        EnsureColumnExists(conn, "class_schedule", "end_minutes", "INTEGER NULL");
        EnsureColumnExists(conn, "slot_tasks", "start_minutes", "INTEGER NULL");
        EnsureColumnExists(conn, "slot_tasks", "end_minutes", "INTEGER NULL");
        EnsureColumnExists(conn, "app_prefs", "tpu_schedule_url", $"TEXT NOT NULL DEFAULT '{ScheduleDefaults.DefaultTpuScheduleUrl}'");
        EnsureColumnExists(conn, "app_prefs", "tpu_last_sync_iso", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "app_prefs", "tpu_school_id", "INTEGER NULL");
        EnsureColumnExists(conn, "app_prefs", "tpu_school_name", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "app_prefs", "tpu_group_name", "TEXT NOT NULL DEFAULT ''");
        InitializeSyncSchema(conn);

        // Ensure default preferences row exists and Sunday is always visible
        bool isFirstInit;
        using (var prefCheck = conn.CreateCommand())
        {
            prefCheck.CommandText = "SELECT COUNT(*) FROM app_prefs WHERE id = 1;";
            long count = (long)(prefCheck.ExecuteScalar() ?? 0L);
            isFirstInit = count == 0;
            if (isFirstInit)
            {
                using var ins = conn.CreateCommand();
                ins.CommandText = """
                    INSERT INTO app_prefs (
                        id, theme, glass_opacity, parity_anchor_monday_iso, parity_anchor_is_even,
                        show_sunday, window_mode, always_on_top, tpu_schedule_url, tpu_last_sync_iso
                    ) VALUES (
                        1, 'light', 0.86, @anchor, 1, 1, 'widget', 0, @tpuUrl, ''
                    );
                    """;
                ins.Parameters.AddWithValue("@anchor", weekMonday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                ins.Parameters.AddWithValue("@tpuUrl", ScheduleDefaults.DefaultTpuScheduleUrl);
                ins.ExecuteNonQuery();
            }
            else
            {
                using var forceSun = conn.CreateCommand();
                forceSun.CommandText = "UPDATE app_prefs SET show_sunday = 1 WHERE id = 1;";
                forceSun.ExecuteNonQuery();
            }
        }

        // Seed only 3 generic example boards on initial database creation
        long totalUserRows;
        using (var cntCmd = conn.CreateCommand())
        {
            cntCmd.CommandText = """
                SELECT (SELECT COUNT(*) FROM boards)
                     + (SELECT COUNT(*) FROM class_schedule)
                     + (SELECT COUNT(*) FROM week_focus)
                     + (SELECT COUNT(*) FROM slot_tasks);
                """;
            totalUserRows = (long)(cntCmd.ExecuteScalar() ?? 0L);
        }

        if (isFirstInit && totalUserRows == 0)
        {
            SeedStarterData(conn);
        }
    }

    private static void EnsureColumnExists(SqliteConnection conn, string table, string column, string sqlDef)
    {
        using var check = conn.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table});";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        reader.Close();

        using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {sqlDef};";
        alter.ExecuteNonQuery();
    }

    private static void SeedStarterData(SqliteConnection conn)
    {
        using var tx = conn.BeginTransaction();

        long InsertBoard(string title, string groupKind, string sticker, int order)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO boards (title, group_kind, sticker, sort_order, sync_id, updated_at, sync_dirty)
                VALUES (@t, @g, @s, @o, @sid, @upd, 1);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@t", title);
            cmd.Parameters.AddWithValue("@g", groupKind);
            cmd.Parameters.AddWithValue("@s", sticker);
            cmd.Parameters.AddWithValue("@o", order);
            cmd.Parameters.AddWithValue("@sid", NewSyncId());
            cmd.Parameters.AddWithValue("@upd", NextUtcIso());
            return (long)(cmd.ExecuteScalar() ?? 0L);
        }

        void InsertBoardTask(long boardId, string title, string dueLabel, bool urgent, bool done, int order)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO board_tasks (board_id, title, due_label, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
                VALUES (@b, @t, @d, @u, @dn, @o, @sid, @upd, 1);
                """;
            cmd.Parameters.AddWithValue("@b", boardId);
            cmd.Parameters.AddWithValue("@t", title);
            cmd.Parameters.AddWithValue("@d", dueLabel);
            cmd.Parameters.AddWithValue("@u", urgent ? 1 : 0);
            cmd.Parameters.AddWithValue("@dn", done ? 1 : 0);
            cmd.Parameters.AddWithValue("@o", order);
            cmd.Parameters.AddWithValue("@sid", NewSyncId());
            cmd.Parameters.AddWithValue("@upd", NextUtcIso());
            cmd.ExecuteNonQuery();
        }

        long bStudy = InsertBoard("Учёба (пример)", "study", "sky", 1);
        InsertBoardTask(bStudy, "Сдать лабораторную работу", "до пт", false, false, 1);
        InsertBoardTask(bStudy, "Подготовиться к коллоквиуму", "срочно", true, false, 2);
        InsertBoardTask(bStudy, "Прикрепить методичку через кнопку 📎", "", false, true, 3);

        long bWork = InsertBoard("Работа (пример)", "work", "coral", 2);
        InsertBoardTask(bWork, "Подготовить отчёт по задачам", "", true, false, 1);
        InsertBoardTask(bWork, "Созвон с командой", "", false, false, 2);

        long bLife = InsertBoard("Личные дела (пример)", "life", "mint", 3);
        InsertBoardTask(bLife, "Тренировка или прогулка", "", false, false, 1);
        InsertBoardTask(bLife, "Записаться к врачу", "", false, false, 2);

        tx.Commit();
    }

    public AppPrefs GetPrefs()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT theme, glass_opacity, parity_anchor_monday_iso, parity_anchor_is_even,
                   show_sunday, window_mode, widget_left, widget_top, always_on_top,
                   tpu_schedule_url, tpu_last_sync_iso,
                   tpu_school_id, tpu_school_name, tpu_group_name
            FROM app_prefs WHERE id = 1;
            """;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new AppPrefs();
        }
        return new AppPrefs
        {
            Theme = r.GetString(0),
            GlassOpacity = r.GetDouble(1),
            ParityAnchorMondayIso = r.GetString(2),
            ParityAnchorIsEven = r.GetInt32(3) == 1,
            ShowSunday = true,
            WindowMode = r.GetString(5),
            WidgetLeft = r.IsDBNull(6) ? null : r.GetDouble(6),
            WidgetTop = r.IsDBNull(7) ? null : r.GetDouble(7),
            AlwaysOnTop = r.GetInt32(8) == 1,
            TpuScheduleUrl = r.IsDBNull(9) ? ScheduleDefaults.DefaultTpuScheduleUrl : r.GetString(9),
            TpuLastSyncIso = r.IsDBNull(10) ? "" : r.GetString(10),
            TpuSchoolId = r.IsDBNull(11) ? null : r.GetInt32(11),
            TpuSchoolName = r.IsDBNull(12) ? "" : r.GetString(12),
            TpuGroupName = r.IsDBNull(13) ? "" : r.GetString(13),
        };
    }

    public void SavePrefs(AppPrefs prefs)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE app_prefs
            SET theme = @theme,
                glass_opacity = @opacity,
                parity_anchor_monday_iso = @anchor,
                parity_anchor_is_even = @isEven,
                show_sunday = 1,
                window_mode = @mode,
                widget_left = @wx,
                widget_top = @wy,
                always_on_top = @top,
                tpu_schedule_url = @tpuUrl,
                tpu_last_sync_iso = @tpuSync,
                tpu_school_id = @tpuSchoolId,
                tpu_school_name = @tpuSchoolName,
                tpu_group_name = @tpuGroupName
            WHERE id = 1;
            """;
        cmd.Parameters.AddWithValue("@theme", prefs.Theme);
        cmd.Parameters.AddWithValue("@opacity", Math.Clamp(prefs.GlassOpacity, 0.72, 0.98));
        cmd.Parameters.AddWithValue("@anchor", prefs.ParityAnchorMondayIso);
        cmd.Parameters.AddWithValue("@isEven", prefs.ParityAnchorIsEven ? 1 : 0);
        cmd.Parameters.AddWithValue("@mode", prefs.WindowMode);
        cmd.Parameters.AddWithValue("@wx", prefs.WidgetLeft.HasValue ? prefs.WidgetLeft.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@wy", prefs.WidgetTop.HasValue ? prefs.WidgetTop.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@top", prefs.AlwaysOnTop ? 1 : 0);
        cmd.Parameters.AddWithValue("@tpuUrl", prefs.TpuScheduleUrl);
        cmd.Parameters.AddWithValue("@tpuSync", prefs.TpuLastSyncIso);
        cmd.Parameters.AddWithValue("@tpuSchoolId", prefs.TpuSchoolId.HasValue ? prefs.TpuSchoolId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@tpuSchoolName", prefs.TpuSchoolName ?? string.Empty);
        cmd.Parameters.AddWithValue("@tpuGroupName", prefs.TpuGroupName ?? string.Empty);
        cmd.ExecuteNonQuery();
    }

    public AppPrefs FlipParity()
    {
        var prefs = GetPrefs();
        prefs.ParityAnchorIsEven = !prefs.ParityAnchorIsEven;
        SavePrefs(prefs);
        return prefs;
    }

    public List<Board> GetBoardsWithTasks()
    {
        using var conn = OpenConnection();
        var boards = new List<Board>();
        var byId = new Dictionary<long, Board>();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, title, group_kind, sticker, sort_order, sync_id, updated_at FROM boards ORDER BY sort_order, id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var b = new Board
                {
                    Id = r.GetInt64(0),
                    Title = r.GetString(1),
                    GroupKind = r.GetString(2),
                    Sticker = r.GetString(3),
                    SortOrder = r.GetInt32(4),
                    SyncId = r.GetString(5),
                    UpdatedAt = r.GetString(6),
                };
                boards.Add(b);
                byId[b.Id] = b;
            }
        }

        using (var tCmd = conn.CreateCommand())
        {
            tCmd.CommandText = """
                SELECT id, board_id, title, due_label, is_urgent, is_done, sort_order, sync_id, updated_at
                FROM board_tasks
                ORDER BY is_done ASC, is_urgent DESC, sort_order ASC, id ASC;
                """;
            using var r = tCmd.ExecuteReader();
            while (r.Read())
            {
                var task = new BoardTask
                {
                    Id = r.GetInt64(0),
                    BoardId = r.GetInt64(1),
                    Title = r.GetString(2),
                    DueLabel = r.GetString(3),
                    IsUrgent = r.GetInt32(4) == 1,
                    IsDone = r.GetInt32(5) == 1,
                    SortOrder = r.GetInt32(6),
                    SyncId = r.GetString(7),
                    UpdatedAt = r.GetString(8),
                };
                if (byId.TryGetValue(task.BoardId, out var board))
                {
                    board.Items.Add(task);
                }
            }
        }

        return boards;
    }

    public Board CreateBoard(string title, string groupKind, string sticker)
    {
        string sid = NewSyncId();
        string upd = NextUtcIso();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO boards (title, group_kind, sticker, sort_order, sync_id, updated_at, sync_dirty)
            VALUES (@t, @g, @s, (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM boards), @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@t", title.Trim());
        cmd.Parameters.AddWithValue("@g", groupKind);
        cmd.Parameters.AddWithValue("@s", sticker);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        long id = (long)(cmd.ExecuteScalar() ?? 0L);
        NotifyLocalDataChanged();
        return new Board { Id = id, SyncId = sid, UpdatedAt = upd, Title = title.Trim(), GroupKind = groupKind, Sticker = sticker };
    }

    public void DeleteBoard(long boardId)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        RecordTombstonesWhere(conn, tx, "board_tasks", "bt.board_id = @id", c => c.Parameters.AddWithValue("@id", boardId));
        RecordTombstone(conn, tx, "boards", boardId);
        using (var delAtt = conn.CreateCommand())
        {
            delAtt.Transaction = tx;
            delAtt.CommandText = "DELETE FROM task_attachments WHERE owner_kind = 'board_task' AND owner_id IN (SELECT id FROM board_tasks WHERE board_id = @id);";
            delAtt.Parameters.AddWithValue("@id", boardId);
            delAtt.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM boards WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", boardId);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        NotifyLocalDataChanged();
    }

    public BoardTask AddBoardTask(long boardId, string title, string dueLabel = "", bool isUrgent = false)
    {
        string sid = NewSyncId();
        string upd = NextUtcIso();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO board_tasks (board_id, title, due_label, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
            VALUES (@b, @t, @d, @u, 0, (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM board_tasks WHERE board_id = @b), @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@b", boardId);
        cmd.Parameters.AddWithValue("@t", title.Trim());
        cmd.Parameters.AddWithValue("@d", dueLabel.Trim());
        cmd.Parameters.AddWithValue("@u", isUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        long id = (long)(cmd.ExecuteScalar() ?? 0L);
        NotifyLocalDataChanged();
        return new BoardTask
        {
            Id = id,
            BoardId = boardId,
            SyncId = sid,
            UpdatedAt = upd,
            Title = title.Trim(),
            DueLabel = dueLabel.Trim(),
            IsUrgent = isUrgent,
        };
    }

    public void SetBoardTaskDone(long taskId, bool done)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "board_tasks", taskId);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE board_tasks SET is_done = @d, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@d", done ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", taskId);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void SetBoardTaskUrgent(long taskId, bool urgent)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "board_tasks", taskId);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE board_tasks SET is_urgent = @u, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@u", urgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", taskId);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void RenameBoardTask(long taskId, string newTitle)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "board_tasks", taskId);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE board_tasks SET title = @t, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@t", newTitle.Trim());
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", taskId);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void DeleteBoardTask(long taskId)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        string parentSid = string.Empty;
        using (var pCmd = conn.CreateCommand())
        {
            pCmd.Transaction = tx;
            pCmd.CommandText = "SELECT b.sync_id FROM board_tasks bt JOIN boards b ON b.id = bt.board_id WHERE bt.id = @id;";
            pCmd.Parameters.AddWithValue("@id", taskId);
            parentSid = pCmd.ExecuteScalar() as string ?? string.Empty;
        }
        RecordTombstone(conn, tx, "board_tasks", taskId, parentSid);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'board_task' AND owner_id = @id;
                DELETE FROM board_tasks WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", taskId);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        NotifyLocalDataChanged();
    }

    public BoardTask RestoreBoardTask(BoardTask task)
    {
        string sid = string.IsNullOrWhiteSpace(task.SyncId) ? NewSyncId() : task.SyncId;
        string upd = NextUtcIso(task.UpdatedAt);
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        ClearTombstone(conn, tx, "board_tasks", sid);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO board_tasks (board_id, title, due_label, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
            VALUES (@b, @t, @d, @u, @dn, @so, @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@b", task.BoardId);
        cmd.Parameters.AddWithValue("@t", task.Title);
        cmd.Parameters.AddWithValue("@d", task.DueLabel);
        cmd.Parameters.AddWithValue("@u", task.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", task.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@so", task.SortOrder);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        task.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        task.SyncId = sid;
        task.UpdatedAt = upd;
        tx.Commit();
        NotifyLocalDataChanged();
        return task;
    }

    public List<WeekFocusItem> GetWeekFocus(string weekStartIso)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, week_start_iso, title, is_urgent, is_done, sort_order, sync_id, updated_at
            FROM week_focus
            WHERE week_start_iso = @w
            ORDER BY is_done ASC, is_urgent DESC, sort_order ASC, id DESC;
            """;
        cmd.Parameters.AddWithValue("@w", weekStartIso);
        var list = new List<WeekFocusItem>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new WeekFocusItem
            {
                Id = r.GetInt64(0),
                WeekStartIso = r.GetString(1),
                Title = r.GetString(2),
                IsUrgent = r.GetInt32(3) == 1,
                IsDone = r.GetInt32(4) == 1,
                SortOrder = r.GetInt32(5),
                SyncId = r.GetString(6),
                UpdatedAt = r.GetString(7),
            });
        }
        return list;
    }

    public WeekFocusItem AddWeekFocus(string weekStartIso, string title, bool isUrgent = false)
    {
        string sid = NewSyncId();
        string upd = NextUtcIso();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO week_focus (week_start_iso, title, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
            VALUES (@w, @t, @u, 0, (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM week_focus WHERE week_start_iso = @w), @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@w", weekStartIso);
        cmd.Parameters.AddWithValue("@t", title.Trim());
        cmd.Parameters.AddWithValue("@u", isUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        long id = (long)(cmd.ExecuteScalar() ?? 0L);
        NotifyLocalDataChanged();
        return new WeekFocusItem { Id = id, SyncId = sid, UpdatedAt = upd, WeekStartIso = weekStartIso, Title = title.Trim(), IsUrgent = isUrgent };
    }

    public void SetWeekFocusDone(long id, bool done)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "week_focus", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE week_focus SET is_done = @d, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@d", done ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void SetWeekFocusUrgent(long id, bool urgent)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "week_focus", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE week_focus SET is_urgent = @u, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@u", urgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void RenameWeekFocus(long id, string newTitle)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "week_focus", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE week_focus SET title = @t, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@t", newTitle.Trim());
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void DeleteWeekFocus(long id)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        RecordTombstone(conn, tx, "week_focus", id);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'week_focus' AND owner_id = @id;
                DELETE FROM week_focus WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        NotifyLocalDataChanged();
    }

    public WeekFocusItem RestoreWeekFocus(WeekFocusItem item)
    {
        string sid = string.IsNullOrWhiteSpace(item.SyncId) ? NewSyncId() : item.SyncId;
        string upd = NextUtcIso(item.UpdatedAt);
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        ClearTombstone(conn, tx, "week_focus", sid);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO week_focus (week_start_iso, title, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
            VALUES (@w, @t, @u, @dn, @so, @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@w", item.WeekStartIso);
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@u", item.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", item.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@so", item.SortOrder);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        item.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        item.SyncId = sid;
        item.UpdatedAt = upd;
        tx.Commit();
        NotifyLocalDataChanged();
        return item;
    }

    public List<ClassScheduleItem> GetAllClasses()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, day_of_week, slot_index, title, room, sticker, parity_rule,
                   shift_anchor_iso, shift_work_days, shift_off_days, is_enabled,
                   exact_date_iso, source, teacher, time_label, start_minutes, end_minutes,
                   sync_id, updated_at
            FROM class_schedule
            ORDER BY day_of_week, slot_index, COALESCE(start_minutes, slot_index * 120), id;
            """;
        var list = new List<ClassScheduleItem>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ClassScheduleItem
            {
                Id = r.GetInt64(0),
                DayOfWeek = r.GetInt32(1),
                SlotIndex = r.GetInt32(2),
                Title = r.GetString(3),
                Room = r.GetString(4),
                Sticker = r.GetString(5),
                ParityRule = r.GetString(6),
                ShiftAnchorIso = r.IsDBNull(7) ? null : r.GetString(7),
                ShiftWorkDays = r.GetInt32(8),
                ShiftOffDays = r.GetInt32(9),
                IsEnabled = r.GetInt32(10) == 1,
                ExactDateIso = r.IsDBNull(11) ? null : r.GetString(11),
                Source = r.IsDBNull(12) ? "manual" : r.GetString(12),
                Teacher = r.IsDBNull(13) ? "" : r.GetString(13),
                TimeLabel = r.IsDBNull(14) ? "" : r.GetString(14),
                StartMinutes = r.IsDBNull(15) ? null : r.GetInt32(15),
                EndMinutes = r.IsDBNull(16) ? null : r.GetInt32(16),
                SyncId = r.GetString(17),
                UpdatedAt = r.GetString(18),
            });
        }
        return list;
    }

    public ClassScheduleItem AddClassItem(ClassScheduleItem item)
    {
        string sid = string.IsNullOrWhiteSpace(item.SyncId) ? NewSyncId() : item.SyncId;
        string upd = NextUtcIso();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO class_schedule (
                day_of_week, slot_index, title, room, sticker, parity_rule,
                shift_anchor_iso, shift_work_days, shift_off_days, is_enabled,
                exact_date_iso, source, teacher, time_label, start_minutes, end_minutes,
                sync_id, updated_at, sync_dirty
            ) VALUES (@d, @s, @t, @r, @st, @p, @sa, @sw, @so, @en, @ed, @src, @tch, @tl, @sm, @em, @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@d", item.DayOfWeek);
        cmd.Parameters.AddWithValue("@s", item.SlotIndex);
        cmd.Parameters.AddWithValue("@t", item.Title.Trim());
        cmd.Parameters.AddWithValue("@r", item.Room.Trim());
        cmd.Parameters.AddWithValue("@st", item.Sticker);
        cmd.Parameters.AddWithValue("@p", item.ParityRule);
        cmd.Parameters.AddWithValue("@sa", item.ShiftAnchorIso is null ? DBNull.Value : item.ShiftAnchorIso);
        cmd.Parameters.AddWithValue("@sw", item.ShiftWorkDays);
        cmd.Parameters.AddWithValue("@so", item.ShiftOffDays);
        cmd.Parameters.AddWithValue("@en", item.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@ed", item.ExactDateIso is null ? DBNull.Value : item.ExactDateIso);
        cmd.Parameters.AddWithValue("@src", item.Source);
        cmd.Parameters.AddWithValue("@tch", item.Teacher);
        cmd.Parameters.AddWithValue("@tl", item.TimeLabel);
        cmd.Parameters.AddWithValue("@sm", item.StartMinutes.HasValue ? item.StartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", item.EndMinutes.HasValue ? item.EndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        item.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        item.SyncId = sid;
        item.UpdatedAt = upd;
        NotifyLocalDataChanged();
        return item;
    }

    public void UpdateClassItem(ClassScheduleItem item)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "class_schedule", item.Id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE class_schedule
            SET day_of_week = @d,
                slot_index = @s,
                title = @t,
                room = @r,
                sticker = @st,
                parity_rule = @p,
                shift_anchor_iso = @sa,
                shift_work_days = @sw,
                shift_off_days = @so,
                exact_date_iso = @ed,
                teacher = @tch,
                time_label = @tl,
                start_minutes = @sm,
                end_minutes = @em,
                updated_at = @upd,
                sync_dirty = 1
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@d", Math.Clamp(item.DayOfWeek, 0, 6));
        cmd.Parameters.AddWithValue("@s", Math.Clamp(item.SlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@t", item.Title.Trim());
        cmd.Parameters.AddWithValue("@r", item.Room.Trim());
        cmd.Parameters.AddWithValue("@st", item.Sticker);
        cmd.Parameters.AddWithValue("@p", item.ParityRule);
        cmd.Parameters.AddWithValue("@sa", item.ShiftAnchorIso is null ? DBNull.Value : item.ShiftAnchorIso);
        cmd.Parameters.AddWithValue("@sw", item.ShiftWorkDays);
        cmd.Parameters.AddWithValue("@so", item.ShiftOffDays);
        cmd.Parameters.AddWithValue("@ed", item.ExactDateIso is null ? DBNull.Value : item.ExactDateIso);
        cmd.Parameters.AddWithValue("@tch", item.Teacher.Trim());
        cmd.Parameters.AddWithValue("@tl", item.TimeLabel.Trim());
        cmd.Parameters.AddWithValue("@sm", item.StartMinutes.HasValue ? item.StartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", item.EndMinutes.HasValue ? item.EndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", item.Id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void MoveClassItem(
        long id,
        int newDayOfWeek,
        int newSlotIndex,
        string? newExactDateIso,
        int? newStartMinutes,
        int? newEndMinutes,
        string newTimeLabel)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "class_schedule", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE class_schedule
            SET day_of_week = @d,
                slot_index = @s,
                exact_date_iso = @ed,
                start_minutes = @sm,
                end_minutes = @em,
                time_label = @tl,
                updated_at = @upd,
                sync_dirty = 1
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@d", Math.Clamp(newDayOfWeek, 0, 6));
        cmd.Parameters.AddWithValue("@s", Math.Clamp(newSlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@ed", newExactDateIso is null ? DBNull.Value : newExactDateIso);
        cmd.Parameters.AddWithValue("@sm", newStartMinutes.HasValue ? newStartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", newEndMinutes.HasValue ? newEndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@tl", newTimeLabel.Trim());
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void ReplaceTpuClasses(
        IEnumerable<ClassScheduleItem> items,
        DateOnly? parityAnchorMonday,
        bool? parityAnchorIsEven,
        string syncIso,
        bool replaceAllTpu = false)
    {
        var itemList = items.ToList();
        string? minDateIso = itemList
            .Where(i => !string.IsNullOrWhiteSpace(i.ExactDateIso))
            .Select(i => i.ExactDateIso!)
            .OrderBy(s => s, StringComparer.Ordinal)
            .FirstOrDefault();

        var prevPrefs = GetPrefs();
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        RecordTombstonesWhere(conn, tx, "class_schedule", "source = 'seed'");
        using (var delSeed = conn.CreateCommand())
        {
            delSeed.Transaction = tx;
            delSeed.CommandText = "DELETE FROM class_schedule WHERE source = 'seed';";
            delSeed.ExecuteNonQuery();
        }

        if (!replaceAllTpu && !string.IsNullOrWhiteSpace(minDateIso))
        {
            RecordTombstonesWhere(
                conn,
                tx,
                "class_schedule",
                "source = 'tpu' AND (exact_date_iso IS NULL OR exact_date_iso >= @minDate)",
                c => c.Parameters.AddWithValue("@minDate", minDateIso));
        }
        else
        {
            RecordTombstonesWhere(conn, tx, "class_schedule", "source = 'tpu'");
        }

        using (var delTpu = conn.CreateCommand())
        {
            delTpu.Transaction = tx;
            if (!replaceAllTpu && !string.IsNullOrWhiteSpace(minDateIso))
            {
                delTpu.CommandText = "DELETE FROM class_schedule WHERE source = 'tpu' AND (exact_date_iso IS NULL OR exact_date_iso >= @minDate);";
                delTpu.Parameters.AddWithValue("@minDate", minDateIso);
            }
            else
            {
                delTpu.CommandText = "DELETE FROM class_schedule WHERE source = 'tpu';";
            }
            delTpu.ExecuteNonQuery();
        }

        // Clean up starter demo classes from earlier DB schema without `source` tag on first TPU sync
        if (string.IsNullOrWhiteSpace(prevPrefs.TpuLastSyncIso))
        {
            string[] oldStarterTitles =
            [
                "Виз прогр (ЛК)", "Математика 2.3 (ЛК)", "Базы данных (ЛР)", "3D-моделирование (ПР)",
                "Код ЦЭУ (ПР)", "Физика 2.0 (ЛК)", "Электив ФКИС", "Базы данных (ЛК)",
                "Физика 2.0 (ПР)", "Рабочий созвон (API)", "Математика 2.3 (ПР)", "Открытый код (ЛР)",
                "UX/UI дизайн (ЛР)", "Виз прогр (ПР)", "3D-моделирование (ЛР)", "Рабочая смена (бэкенд)",
                "UX/UI дизайн (ПР)", "Базы данных (курсовая)", "UX/UI лаба 10 (кнопки)",
                "Сверка рабочих задач", "Тренировка / Физра"
            ];
            foreach (string oldTitle in oldStarterTitles)
            {
                RecordTombstonesWhere(
                    conn,
                    tx,
                    "class_schedule",
                    "source = 'manual' AND exact_date_iso IS NULL AND title = @t",
                    c => c.Parameters.AddWithValue("@t", oldTitle));
                using var delOld = conn.CreateCommand();
                delOld.Transaction = tx;
                delOld.CommandText = "DELETE FROM class_schedule WHERE source = 'manual' AND exact_date_iso IS NULL AND title = @t;";
                delOld.Parameters.AddWithValue("@t", oldTitle);
                delOld.ExecuteNonQuery();
            }
        }

        foreach (var item in itemList)
        {
            string sid = NewSyncId();
            string upd = NextUtcIso();
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO class_schedule (
                    day_of_week, slot_index, title, room, sticker, parity_rule,
                    shift_anchor_iso, shift_work_days, shift_off_days, is_enabled,
                    exact_date_iso, source, teacher, time_label, start_minutes, end_minutes,
                    sync_id, updated_at, sync_dirty
                ) VALUES (@d, @s, @t, @r, @st, @p, NULL, 2, 2, 1, @ed, 'tpu', @tch, @tl, @sm, @em, @sid, @upd, 1);
                """;
            ins.Parameters.AddWithValue("@d", item.DayOfWeek);
            ins.Parameters.AddWithValue("@s", item.SlotIndex);
            ins.Parameters.AddWithValue("@t", item.Title);
            ins.Parameters.AddWithValue("@r", item.Room);
            ins.Parameters.AddWithValue("@st", item.Sticker);
            ins.Parameters.AddWithValue("@p", item.ParityRule);
            ins.Parameters.AddWithValue("@ed", item.ExactDateIso is null ? DBNull.Value : item.ExactDateIso);
            ins.Parameters.AddWithValue("@tch", item.Teacher);
            ins.Parameters.AddWithValue("@tl", item.TimeLabel);
            ins.Parameters.AddWithValue("@sm", item.StartMinutes.HasValue ? item.StartMinutes.Value : DBNull.Value);
            ins.Parameters.AddWithValue("@em", item.EndMinutes.HasValue ? item.EndMinutes.Value : DBNull.Value);
            ins.Parameters.AddWithValue("@sid", sid);
            ins.Parameters.AddWithValue("@upd", upd);
            ins.ExecuteNonQuery();
        }

        using (var upd = conn.CreateCommand())
        {
            upd.Transaction = tx;
            if (parityAnchorMonday.HasValue && parityAnchorIsEven.HasValue)
            {
                upd.CommandText = """
                    UPDATE app_prefs
                    SET tpu_last_sync_iso = @sync,
                        parity_anchor_monday_iso = @anchor,
                        parity_anchor_is_even = @isEven
                    WHERE id = 1;
                    """;
                upd.Parameters.AddWithValue("@anchor", parityAnchorMonday.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                upd.Parameters.AddWithValue("@isEven", parityAnchorIsEven.Value ? 1 : 0);
            }
            else
            {
                upd.CommandText = "UPDATE app_prefs SET tpu_last_sync_iso = @sync WHERE id = 1;";
            }
            upd.Parameters.AddWithValue("@sync", syncIso);
            upd.ExecuteNonQuery();
        }

        tx.Commit();
        NotifyLocalDataChanged();
    }

    public void SetClassEnabled(long id, bool enabled)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "class_schedule", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE class_schedule SET is_enabled = @en, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@en", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void DeleteClassItem(long id)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        RecordTombstone(conn, tx, "class_schedule", id);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'class_item' AND owner_id = @id;
                DELETE FROM class_schedule WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        NotifyLocalDataChanged();
    }

    public List<SlotTask> GetSlotTasksForWeek(DateOnly weekStart) =>
        GetSlotTasksInRange(weekStart, weekStart.AddDays(6));

    public List<SlotTask> GetSlotTasksInRange(DateOnly startDate, DateOnly endDate)
    {
        string startIso = startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string endIso = endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, date_iso, slot_index, title, sticker, is_urgent, is_done, start_minutes, end_minutes, sync_id, updated_at
            FROM slot_tasks
            WHERE date_iso >= @s AND date_iso <= @e
            ORDER BY date_iso, slot_index, COALESCE(start_minutes, slot_index * 120), id;
            """;
        cmd.Parameters.AddWithValue("@s", startIso);
        cmd.Parameters.AddWithValue("@e", endIso);

        var list = new List<SlotTask>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SlotTask
            {
                Id = r.GetInt64(0),
                DateIso = r.GetString(1),
                SlotIndex = r.GetInt32(2),
                Title = r.GetString(3),
                Sticker = r.GetString(4),
                IsUrgent = r.GetInt32(5) == 1,
                IsDone = r.GetInt32(6) == 1,
                StartMinutes = r.IsDBNull(7) ? null : r.GetInt32(7),
                EndMinutes = r.IsDBNull(8) ? null : r.GetInt32(8),
                SyncId = r.GetString(9),
                UpdatedAt = r.GetString(10),
            });
        }
        return list;
    }

    public SlotTask AddSlotTask(
        string dateIso,
        int slotIndex,
        string title,
        string sticker = "butter",
        bool isUrgent = false,
        int? startMinutes = null,
        int? endMinutes = null)
    {
        int clampedSlot = Math.Clamp(slotIndex, 0, 6);
        string sid = NewSyncId();
        string upd = NextUtcIso();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO slot_tasks (date_iso, slot_index, title, sticker, is_urgent, is_done, start_minutes, end_minutes, sync_id, updated_at, sync_dirty)
            VALUES (@d, @s, @t, @st, @u, 0, @sm, @em, @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@d", dateIso);
        cmd.Parameters.AddWithValue("@s", clampedSlot);
        cmd.Parameters.AddWithValue("@t", title.Trim());
        cmd.Parameters.AddWithValue("@st", sticker);
        cmd.Parameters.AddWithValue("@u", isUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@sm", startMinutes.HasValue ? startMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", endMinutes.HasValue ? endMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        long id = (long)(cmd.ExecuteScalar() ?? 0L);
        NotifyLocalDataChanged();
        return new SlotTask
        {
            Id = id,
            SyncId = sid,
            UpdatedAt = upd,
            DateIso = dateIso,
            SlotIndex = clampedSlot,
            Title = title.Trim(),
            Sticker = sticker,
            IsUrgent = isUrgent,
            StartMinutes = startMinutes,
            EndMinutes = endMinutes,
        };
    }

    public void SetSlotTaskDone(long id, bool done)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "slot_tasks", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE slot_tasks SET is_done = @d, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@d", done ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void SetSlotTaskUrgent(long id, bool urgent)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "slot_tasks", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE slot_tasks SET is_urgent = @u, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@u", urgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void MoveSlotTask(
        long id,
        string newDateIso,
        int newSlotIndex,
        int? newStartMinutes = null,
        int? newEndMinutes = null)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "slot_tasks", id);
        using var cmd = conn.CreateCommand();
        if (newStartMinutes.HasValue && newEndMinutes.HasValue)
        {
            cmd.CommandText = "UPDATE slot_tasks SET date_iso = @d, slot_index = @s, start_minutes = @sm, end_minutes = @em, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
            cmd.Parameters.AddWithValue("@sm", newStartMinutes.Value);
            cmd.Parameters.AddWithValue("@em", newEndMinutes.Value);
        }
        else
        {
            cmd.CommandText = "UPDATE slot_tasks SET date_iso = @d, slot_index = @s, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        }
        cmd.Parameters.AddWithValue("@d", newDateIso);
        cmd.Parameters.AddWithValue("@s", Math.Clamp(newSlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void UpdateSlotTask(SlotTask task)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "slot_tasks", task.Id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE slot_tasks
            SET date_iso = @d,
                slot_index = @s,
                title = @t,
                sticker = @st,
                is_urgent = @u,
                is_done = @dn,
                start_minutes = @sm,
                end_minutes = @em,
                updated_at = @upd,
                sync_dirty = 1
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@d", task.DateIso);
        cmd.Parameters.AddWithValue("@s", Math.Clamp(task.SlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@t", task.Title.Trim());
        cmd.Parameters.AddWithValue("@st", task.Sticker);
        cmd.Parameters.AddWithValue("@u", task.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", task.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@sm", task.StartMinutes.HasValue ? task.StartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", task.EndMinutes.HasValue ? task.EndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", task.Id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void RenameSlotTask(long id, string newTitle)
    {
        using var conn = OpenConnection();
        string upd = GetNextRowTimestamp(conn, "slot_tasks", id);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE slot_tasks SET title = @t, updated_at = @upd, sync_dirty = 1 WHERE id = @id;";
        cmd.Parameters.AddWithValue("@t", newTitle.Trim());
        cmd.Parameters.AddWithValue("@upd", upd);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
        NotifyLocalDataChanged();
    }

    public void DeleteSlotTask(long id)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        RecordTombstone(conn, tx, "slot_tasks", id);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'slot_task' AND owner_id = @id;
                DELETE FROM slot_tasks WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        NotifyLocalDataChanged();
    }

    public SlotTask RestoreSlotTask(SlotTask task)
    {
        string sid = string.IsNullOrWhiteSpace(task.SyncId) ? NewSyncId() : task.SyncId;
        string upd = NextUtcIso(task.UpdatedAt);
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        ClearTombstone(conn, tx, "slot_tasks", sid);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO slot_tasks (date_iso, slot_index, title, sticker, is_urgent, is_done, start_minutes, end_minutes, sync_id, updated_at, sync_dirty)
            VALUES (@d, @s, @t, @st, @u, @dn, @sm, @em, @sid, @upd, 1);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@d", task.DateIso);
        cmd.Parameters.AddWithValue("@s", task.SlotIndex);
        cmd.Parameters.AddWithValue("@t", task.Title);
        cmd.Parameters.AddWithValue("@st", task.Sticker);
        cmd.Parameters.AddWithValue("@u", task.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", task.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@sm", task.StartMinutes.HasValue ? task.StartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", task.EndMinutes.HasValue ? task.EndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@sid", sid);
        cmd.Parameters.AddWithValue("@upd", upd);
        task.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        task.SyncId = sid;
        task.UpdatedAt = upd;
        tx.Commit();
        NotifyLocalDataChanged();
        return task;
    }

    public List<TaskAttachment> GetAttachments(string ownerKind, long ownerId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, owner_kind, owner_id, file_path, display_name, added_iso
            FROM task_attachments
            WHERE owner_kind = @k AND owner_id = @oid
            ORDER BY id ASC;
            """;
        cmd.Parameters.AddWithValue("@k", ownerKind);
        cmd.Parameters.AddWithValue("@oid", ownerId);

        var list = new List<TaskAttachment>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new TaskAttachment
            {
                Id = r.GetInt64(0),
                OwnerKind = r.GetString(1),
                OwnerId = r.GetInt64(2),
                FilePath = r.GetString(3),
                DisplayName = r.GetString(4),
                AddedIso = r.GetString(5),
            });
        }
        return list;
    }

    public Dictionary<long, int> GetAttachmentCounts(string ownerKind)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT owner_id, COUNT(*)
            FROM task_attachments
            WHERE owner_kind = @k
            GROUP BY owner_id;
            """;
        cmd.Parameters.AddWithValue("@k", ownerKind);

        var map = new Dictionary<long, int>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[r.GetInt64(0)] = r.GetInt32(1);
        }
        return map;
    }

    public TaskAttachment AddAttachment(string ownerKind, long ownerId, string filePath, string? displayName = null)
    {
        string cleanedPath = filePath.Trim();
        string cleanedName = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileName(cleanedPath.TrimEnd('\\', '/'))
            : displayName.Trim();
        if (string.IsNullOrWhiteSpace(cleanedName))
        {
            cleanedName = cleanedPath;
        }

        using var conn = OpenConnection();
        using (var dupCmd = conn.CreateCommand())
        {
            dupCmd.CommandText = """
                SELECT id, owner_kind, owner_id, file_path, display_name, added_iso
                FROM task_attachments
                WHERE owner_kind = @k AND owner_id = @oid AND LOWER(file_path) = LOWER(@p)
                LIMIT 1;
                """;
            dupCmd.Parameters.AddWithValue("@k", ownerKind);
            dupCmd.Parameters.AddWithValue("@oid", ownerId);
            dupCmd.Parameters.AddWithValue("@p", cleanedPath);
            using var r = dupCmd.ExecuteReader();
            if (r.Read())
            {
                return new TaskAttachment
                {
                    Id = r.GetInt64(0),
                    OwnerKind = r.GetString(1),
                    OwnerId = r.GetInt64(2),
                    FilePath = r.GetString(3),
                    DisplayName = r.GetString(4),
                    AddedIso = r.GetString(5),
                };
            }
        }

        string addedIso = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO task_attachments (owner_kind, owner_id, file_path, display_name, added_iso)
            VALUES (@k, @oid, @p, @n, @a);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@k", ownerKind);
        cmd.Parameters.AddWithValue("@oid", ownerId);
        cmd.Parameters.AddWithValue("@p", cleanedPath);
        cmd.Parameters.AddWithValue("@n", cleanedName);
        cmd.Parameters.AddWithValue("@a", addedIso);
        long id = (long)(cmd.ExecuteScalar() ?? 0L);

        return new TaskAttachment
        {
            Id = id,
            OwnerKind = ownerKind,
            OwnerId = ownerId,
            FilePath = cleanedPath,
            DisplayName = cleanedName,
            AddedIso = addedIso,
        };
    }

    public void DeleteAttachment(long attachmentId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM task_attachments WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", attachmentId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAttachmentsForOwner(string ownerKind, long ownerId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM task_attachments WHERE owner_kind = @k AND owner_id = @oid;";
        cmd.Parameters.AddWithValue("@k", ownerKind);
        cmd.Parameters.AddWithValue("@oid", ownerId);
        cmd.ExecuteNonQuery();
    }

    public void CopyAttachments(string fromKind, long fromId, string toKind, long toId)
    {
        foreach (var att in GetAttachments(fromKind, fromId))
        {
            AddAttachment(toKind, toId, att.FilePath, att.DisplayName);
        }
    }

    public void ClearAllUserData()
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (string table in new[] { "board_tasks", "boards", "week_focus", "class_schedule", "slot_tasks" })
        {
            RecordTombstonesWhere(conn, tx, table, "1 = 1");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM task_attachments;
            DELETE FROM board_tasks;
            DELETE FROM boards;
            DELETE FROM week_focus;
            DELETE FROM class_schedule;
            DELETE FROM slot_tasks;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        NotifyLocalDataChanged();
    }
}

using System.Globalization;
using Microsoft.Data.Sqlite;
using WeekPulse.Models;

namespace WeekPulse.Data;

public sealed partial class WeekPulseDb
{
    private static readonly string[] SyncedTables =
        ["boards", "board_tasks", "week_focus", "slot_tasks", "class_schedule"];

    private static readonly object SyncClockLock = new();
    private static long _lastSyncTicks;

    public event Action? LocalDataChanged;

    private void NotifyLocalDataChanged() => LocalDataChanged?.Invoke();

    internal static string NewSyncId() => Guid.NewGuid().ToString("D");

    internal static string NextUtcIso(string? previousIso = null)
    {
        lock (SyncClockLock)
        {
            long nowTicks = DateTimeOffset.UtcNow.UtcTicks;
            if (!string.IsNullOrWhiteSpace(previousIso)
                && DateTimeOffset.TryParse(
                    previousIso,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var existing))
            {
                long prevTicks = existing.ToUniversalTime().UtcTicks;
                if (nowTicks <= prevTicks)
                {
                    nowTicks = prevTicks + TimeSpan.TicksPerMillisecond;
                }
            }
            if (nowTicks <= _lastSyncTicks)
            {
                nowTicks = _lastSyncTicks + TimeSpan.TicksPerMillisecond;
            }
            _lastSyncTicks = nowTicks;
            return new DateTimeOffset(nowTicks, TimeSpan.Zero)
                .ToString("O", CultureInfo.InvariantCulture);
        }
    }

    private static void InitializeSyncSchema(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS sync_state (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    server_url TEXT NOT NULL DEFAULT 'http://192.168.31.217:8443',
                    username TEXT NOT NULL DEFAULT '',
                    token TEXT NOT NULL DEFAULT '',
                    cursor INTEGER NOT NULL DEFAULT 0,
                    last_sync_iso TEXT NOT NULL DEFAULT '',
                    auth_prompt_seen INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS sync_tombstones (
                    table_name TEXT NOT NULL,
                    sync_id TEXT NOT NULL,
                    parent_sync_id TEXT NOT NULL DEFAULT '',
                    deleted_at TEXT NOT NULL,
                    PRIMARY KEY (table_name, sync_id)
                );
                INSERT OR IGNORE INTO sync_state (id, server_url, username, token, cursor, last_sync_iso, auth_prompt_seen)
                VALUES (1, 'http://192.168.31.217:8443', '', '', 0, '', 0);
                """;
            cmd.ExecuteNonQuery();
        }

        EnsureColumnExists(conn, "sync_state", "auth_prompt_seen", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(conn, "sync_tombstones", "parent_sync_id", "TEXT NOT NULL DEFAULT ''");

        foreach (string table in SyncedTables)
        {
            EnsureColumnExists(conn, table, "sync_id", "TEXT NOT NULL DEFAULT ''");
            EnsureColumnExists(conn, table, "updated_at", "TEXT NOT NULL DEFAULT ''");
            EnsureColumnExists(conn, table, "sync_dirty", "INTEGER NOT NULL DEFAULT 1");
            BackfillSyncMetadata(conn, table);

            using var idx = conn.CreateCommand();
            idx.CommandText = $"CREATE UNIQUE INDEX IF NOT EXISTS idx_{table}_sync_id ON {table}(sync_id);";
            idx.ExecuteNonQuery();
        }
    }

    private static void BackfillSyncMetadata(SqliteConnection conn, string table)
    {
        var missing = new List<(long Id, string SyncId, string UpdatedAt)>();
        using (var sel = conn.CreateCommand())
        {
            sel.CommandText = $"SELECT id, sync_id, updated_at FROM {table} WHERE sync_id = '' OR updated_at = '';";
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                missing.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
            }
        }
        if (missing.Count == 0)
        {
            return;
        }

        using var tx = conn.BeginTransaction();
        foreach (var row in missing)
        {
            string sid = string.IsNullOrWhiteSpace(row.SyncId) ? NewSyncId() : row.SyncId;
            string upd = string.IsNullOrWhiteSpace(row.UpdatedAt) ? NextUtcIso() : row.UpdatedAt;
            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = $"UPDATE {table} SET sync_id = @s, updated_at = @u, sync_dirty = 1 WHERE id = @id;";
            updCmd.Parameters.AddWithValue("@s", sid);
            updCmd.Parameters.AddWithValue("@u", upd);
            updCmd.Parameters.AddWithValue("@id", row.Id);
            updCmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static string GetNextRowTimestamp(
        SqliteConnection conn, string table, long id, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT updated_at FROM {table} WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        string? prev = cmd.ExecuteScalar() as string;
        return NextUtcIso(prev);
    }

    private static void RecordTombstone(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string table,
        long id,
        string parentSyncId = "")
    {
        using var sel = conn.CreateCommand();
        sel.Transaction = tx;
        sel.CommandText = $"SELECT sync_id, updated_at FROM {table} WHERE id = @id;";
        sel.Parameters.AddWithValue("@id", id);
        using var r = sel.ExecuteReader();
        if (!r.Read())
        {
            return;
        }
        string syncId = r.GetString(0);
        string prevUpdated = r.GetString(1);
        r.Close();

        InsertTombstoneRow(conn, tx, table, syncId, parentSyncId, NextUtcIso(prevUpdated));
    }

    private static void RecordTombstonesWhere(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string table,
        string whereSql,
        Action<SqliteCommand>? bindParams = null)
    {
        var items = new List<(string SyncId, string UpdatedAt, string ParentSyncId)>();
        using (var sel = conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = table == "board_tasks"
                ? $"SELECT bt.sync_id, bt.updated_at, COALESCE(b.sync_id, '') FROM board_tasks bt LEFT JOIN boards b ON b.id = bt.board_id WHERE {whereSql};"
                : $"SELECT sync_id, updated_at, '' FROM {table} WHERE {whereSql};";
            bindParams?.Invoke(sel);
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                items.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
            }
        }
        foreach (var item in items)
        {
            InsertTombstoneRow(conn, tx, table, item.SyncId, item.ParentSyncId, NextUtcIso(item.UpdatedAt));
        }
    }

    private static void InsertTombstoneRow(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string table,
        string syncId,
        string parentSyncId,
        string deletedAt)
    {
        if (string.IsNullOrWhiteSpace(syncId))
        {
            return;
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_tombstones (table_name, sync_id, parent_sync_id, deleted_at)
            VALUES (@t, @s, @p, @d)
            ON CONFLICT(table_name, sync_id) DO UPDATE SET
                parent_sync_id = CASE WHEN excluded.parent_sync_id <> '' THEN excluded.parent_sync_id ELSE sync_tombstones.parent_sync_id END,
                deleted_at = excluded.deleted_at;
            """;
        cmd.Parameters.AddWithValue("@t", table);
        cmd.Parameters.AddWithValue("@s", syncId);
        cmd.Parameters.AddWithValue("@p", parentSyncId);
        cmd.Parameters.AddWithValue("@d", deletedAt);
        cmd.ExecuteNonQuery();
    }

    private static void ClearTombstone(
        SqliteConnection conn, SqliteTransaction? tx, string table, string syncId)
    {
        if (string.IsNullOrWhiteSpace(syncId))
        {
            return;
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM sync_tombstones WHERE table_name = @t AND sync_id = @s;";
        cmd.Parameters.AddWithValue("@t", table);
        cmd.Parameters.AddWithValue("@s", syncId);
        cmd.ExecuteNonQuery();
    }

    public SyncConfig GetSyncConfig()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT server_url, username, token, cursor, last_sync_iso, auth_prompt_seen FROM sync_state WHERE id = 1;";
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new SyncConfig();
        }
        string storedUrl = r.GetString(0);
        return new SyncConfig
        {
            ServerUrl = string.IsNullOrWhiteSpace(storedUrl) ? SyncConfig.DefaultServerUrl : storedUrl,
            Username = r.GetString(1),
            Token = r.GetString(2),
            Cursor = r.GetInt64(3),
            LastSyncIso = r.GetString(4),
            AuthPromptSeen = r.GetInt32(5) == 1,
        };
    }

    public void SaveSyncConfig(SyncConfig config)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE sync_state
            SET server_url = @url,
                username = @user,
                token = @tok,
                cursor = @cur,
                last_sync_iso = @last,
                auth_prompt_seen = @seen
            WHERE id = 1;
            """;
        cmd.Parameters.AddWithValue("@url", config.ServerUrl.Trim().TrimEnd('/'));
        cmd.Parameters.AddWithValue("@user", config.Username.Trim());
        cmd.Parameters.AddWithValue("@tok", config.Token);
        cmd.Parameters.AddWithValue("@cur", config.Cursor);
        cmd.Parameters.AddWithValue("@last", config.LastSyncIso);
        cmd.Parameters.AddWithValue("@seen", config.AuthPromptSeen ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void MarkAuthPromptSeen(string? serverUrl = null)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(serverUrl))
        {
            cmd.CommandText = "UPDATE sync_state SET auth_prompt_seen = 1, server_url = @url WHERE id = 1;";
            cmd.Parameters.AddWithValue("@url", serverUrl.Trim().TrimEnd('/'));
        }
        else
        {
            cmd.CommandText = "UPDATE sync_state SET auth_prompt_seen = 1 WHERE id = 1;";
        }
        cmd.ExecuteNonQuery();
    }

    public void MarkAllDirtyForFullPush()
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (string table in SyncedTables)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"UPDATE {table} SET sync_dirty = 1;";
            cmd.ExecuteNonQuery();
        }
        using (var cur = conn.CreateCommand())
        {
            cur.Transaction = tx;
            cur.CommandText = "UPDATE sync_state SET cursor = 0 WHERE id = 1;";
            cur.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public SyncChangesDto ExportPendingSyncChanges()
    {
        using var conn = OpenConnection();
        var dto = new SyncChangesDto();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_id, title, group_kind, sticker, sort_order, updated_at
                FROM boards WHERE sync_dirty = 1;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dto.Boards.Add(new SyncBoardDto
                {
                    SyncId = r.GetString(0),
                    Title = r.GetString(1),
                    GroupKind = r.GetString(2),
                    Sticker = r.GetString(3),
                    SortOrder = r.GetInt32(4),
                    UpdatedAt = r.GetString(5),
                    IsDeleted = false,
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT bt.sync_id, b.sync_id, bt.title, bt.due_label, bt.is_urgent, bt.is_done, bt.sort_order, bt.updated_at
                FROM board_tasks bt
                JOIN boards b ON b.id = bt.board_id
                WHERE bt.sync_dirty = 1;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dto.BoardTasks.Add(new SyncBoardTaskDto
                {
                    SyncId = r.GetString(0),
                    BoardSyncId = r.GetString(1),
                    Title = r.GetString(2),
                    DueLabel = r.GetString(3),
                    IsUrgent = r.GetInt32(4) == 1,
                    IsDone = r.GetInt32(5) == 1,
                    SortOrder = r.GetInt32(6),
                    UpdatedAt = r.GetString(7),
                    IsDeleted = false,
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_id, week_start_iso, title, is_urgent, is_done, sort_order, updated_at
                FROM week_focus WHERE sync_dirty = 1;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dto.WeekFocus.Add(new SyncWeekFocusDto
                {
                    SyncId = r.GetString(0),
                    WeekStartIso = r.GetString(1),
                    Title = r.GetString(2),
                    IsUrgent = r.GetInt32(3) == 1,
                    IsDone = r.GetInt32(4) == 1,
                    SortOrder = r.GetInt32(5),
                    UpdatedAt = r.GetString(6),
                    IsDeleted = false,
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_id, date_iso, slot_index, title, sticker, is_urgent, is_done, start_minutes, end_minutes, updated_at
                FROM slot_tasks WHERE sync_dirty = 1;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dto.SlotTasks.Add(new SyncSlotTaskDto
                {
                    SyncId = r.GetString(0),
                    DateIso = r.GetString(1),
                    SlotIndex = r.GetInt32(2),
                    Title = r.GetString(3),
                    Sticker = r.GetString(4),
                    IsUrgent = r.GetInt32(5) == 1,
                    IsDone = r.GetInt32(6) == 1,
                    StartMinutes = r.IsDBNull(7) ? null : r.GetInt32(7),
                    EndMinutes = r.IsDBNull(8) ? null : r.GetInt32(8),
                    UpdatedAt = r.GetString(9),
                    IsDeleted = false,
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_id, day_of_week, slot_index, title, room, sticker, parity_rule,
                       shift_anchor_iso, shift_work_days, shift_off_days, is_enabled,
                       exact_date_iso, source, teacher, time_label, start_minutes, end_minutes, updated_at
                FROM class_schedule WHERE sync_dirty = 1;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dto.ClassSchedule.Add(new SyncClassDto
                {
                    SyncId = r.GetString(0),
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
                    Source = r.GetString(12),
                    Teacher = r.GetString(13),
                    TimeLabel = r.GetString(14),
                    StartMinutes = r.IsDBNull(15) ? null : r.GetInt32(15),
                    EndMinutes = r.IsDBNull(16) ? null : r.GetInt32(16),
                    UpdatedAt = r.GetString(17),
                    IsDeleted = false,
                });
            }
        }

        using (var tombCmd = conn.CreateCommand())
        {
            tombCmd.CommandText = "SELECT table_name, sync_id, parent_sync_id, deleted_at FROM sync_tombstones;";
            using var r = tombCmd.ExecuteReader();
            while (r.Read())
            {
                string table = r.GetString(0);
                string sid = r.GetString(1);
                string parentSid = r.GetString(2);
                string deletedAt = r.GetString(3);
                switch (table)
                {
                    case "boards":
                        dto.Boards.Add(new SyncBoardDto { SyncId = sid, UpdatedAt = deletedAt, IsDeleted = true });
                        break;
                    case "board_tasks":
                        dto.BoardTasks.Add(new SyncBoardTaskDto
                        {
                            SyncId = sid,
                            BoardSyncId = string.IsNullOrWhiteSpace(parentSid) ? "deleted" : parentSid,
                            UpdatedAt = deletedAt,
                            IsDeleted = true,
                        });
                        break;
                    case "week_focus":
                        dto.WeekFocus.Add(new SyncWeekFocusDto { SyncId = sid, UpdatedAt = deletedAt, IsDeleted = true });
                        break;
                    case "slot_tasks":
                        dto.SlotTasks.Add(new SyncSlotTaskDto { SyncId = sid, UpdatedAt = deletedAt, IsDeleted = true });
                        break;
                    case "class_schedule":
                        dto.ClassSchedule.Add(new SyncClassDto { SyncId = sid, UpdatedAt = deletedAt, IsDeleted = true });
                        break;
                }
            }
        }

        return dto;
    }

    public SyncResult ApplySyncResponse(SyncChangesDto pushed, SyncResponseDto response)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        AckPushed(conn, tx, "boards", pushed.Boards.Select(x => (x.SyncId, x.UpdatedAt, x.IsDeleted)));
        AckPushed(conn, tx, "board_tasks", pushed.BoardTasks.Select(x => (x.SyncId, x.UpdatedAt, x.IsDeleted)));
        AckPushed(conn, tx, "week_focus", pushed.WeekFocus.Select(x => (x.SyncId, x.UpdatedAt, x.IsDeleted)));
        AckPushed(conn, tx, "slot_tasks", pushed.SlotTasks.Select(x => (x.SyncId, x.UpdatedAt, x.IsDeleted)));
        AckPushed(conn, tx, "class_schedule", pushed.ClassSchedule.Select(x => (x.SyncId, x.UpdatedAt, x.IsDeleted)));

        bool changed = false;
        foreach (var b in response.Changes.Boards)
        {
            changed |= ApplyRemoteBoard(conn, tx, b);
        }
        foreach (var bt in response.Changes.BoardTasks)
        {
            changed |= ApplyRemoteBoardTask(conn, tx, bt);
        }
        foreach (var wf in response.Changes.WeekFocus)
        {
            changed |= ApplyRemoteWeekFocus(conn, tx, wf);
        }
        foreach (var st in response.Changes.SlotTasks)
        {
            changed |= ApplyRemoteSlotTask(conn, tx, st);
        }
        foreach (var cl in response.Changes.ClassSchedule)
        {
            changed |= ApplyRemoteClassItem(conn, tx, cl);
        }

        string syncedAt = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);
        using (var stCmd = conn.CreateCommand())
        {
            stCmd.Transaction = tx;
            stCmd.CommandText = "UPDATE sync_state SET cursor = @cur, last_sync_iso = @last WHERE id = 1;";
            stCmd.Parameters.AddWithValue("@cur", response.NewCursor);
            stCmd.Parameters.AddWithValue("@last", syncedAt);
            stCmd.ExecuteNonQuery();
        }

        tx.Commit();
        return new SyncResult(changed, response.NewCursor, syncedAt);
    }

    private static void AckPushed(
        SqliteConnection conn,
        SqliteTransaction tx,
        string table,
        IEnumerable<(string SyncId, string UpdatedAt, bool IsDeleted)> sent)
    {
        foreach (var item in sent)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            if (item.IsDeleted)
            {
                cmd.CommandText = "DELETE FROM sync_tombstones WHERE table_name = @t AND sync_id = @s AND deleted_at = @u;";
                cmd.Parameters.AddWithValue("@t", table);
            }
            else
            {
                cmd.CommandText = $"UPDATE {table} SET sync_dirty = 0 WHERE sync_id = @s AND updated_at = @u;";
            }
            cmd.Parameters.AddWithValue("@s", item.SyncId);
            cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
            cmd.ExecuteNonQuery();
        }
    }

    private static int CompareIsoUtc(string a, string b)
    {
        if (DateTimeOffset.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var da)
            && DateTimeOffset.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var db))
        {
            return DateTimeOffset.Compare(da.ToUniversalTime(), db.ToUniversalTime());
        }
        return string.CompareOrdinal(a, b);
    }

    private static bool CanApplyRemote(
        SqliteConnection conn,
        SqliteTransaction tx,
        string table,
        string syncId,
        string remoteUpdatedAt,
        out long existingId)
    {
        existingId = 0;
        using (var rowCmd = conn.CreateCommand())
        {
            rowCmd.Transaction = tx;
            rowCmd.CommandText = $"SELECT id, updated_at, sync_dirty FROM {table} WHERE sync_id = @s;";
            rowCmd.Parameters.AddWithValue("@s", syncId);
            using var r = rowCmd.ExecuteReader();
            if (r.Read())
            {
                existingId = r.GetInt64(0);
                string localUpd = r.GetString(1);
                bool dirty = r.GetInt32(2) == 1;
                int cmp = CompareIsoUtc(remoteUpdatedAt, localUpd);
                if (cmp < 0)
                {
                    return false;
                }
                if (cmp == 0 && !dirty)
                {
                    return false;
                }
                return true;
            }
        }

        using var tombCmd = conn.CreateCommand();
        tombCmd.Transaction = tx;
        tombCmd.CommandText = "SELECT deleted_at FROM sync_tombstones WHERE table_name = @t AND sync_id = @s;";
        tombCmd.Parameters.AddWithValue("@t", table);
        tombCmd.Parameters.AddWithValue("@s", syncId);
        if (tombCmd.ExecuteScalar() is string deletedAt)
        {
            return CompareIsoUtc(remoteUpdatedAt, deletedAt) > 0;
        }
        return true;
    }

    private static bool ApplyRemoteBoard(SqliteConnection conn, SqliteTransaction tx, SyncBoardDto item)
    {
        if (!CanApplyRemote(conn, tx, "boards", item.SyncId, item.UpdatedAt, out long existingId))
        {
            return false;
        }
        if (item.IsDeleted)
        {
            ClearTombstone(conn, tx, "boards", item.SyncId);
            if (existingId <= 0)
            {
                return false;
            }
            using var delAtt = conn.CreateCommand();
            delAtt.Transaction = tx;
            delAtt.CommandText = "DELETE FROM task_attachments WHERE owner_kind = 'board_task' AND owner_id IN (SELECT id FROM board_tasks WHERE board_id = @id);";
            delAtt.Parameters.AddWithValue("@id", existingId);
            delAtt.ExecuteNonQuery();

            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM boards WHERE id = @id;";
            del.Parameters.AddWithValue("@id", existingId);
            del.ExecuteNonQuery();
            return true;
        }

        ClearTombstone(conn, tx, "boards", item.SyncId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = existingId > 0
            ? """
              UPDATE boards
              SET title = @t, group_kind = @g, sticker = @st, sort_order = @so, updated_at = @u, sync_dirty = 0
              WHERE id = @id;
              """
            : """
              INSERT INTO boards (title, group_kind, sticker, sort_order, sync_id, updated_at, sync_dirty)
              VALUES (@t, @g, @st, @so, @sid, @u, 0);
              """;
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@g", item.GroupKind);
        cmd.Parameters.AddWithValue("@st", item.Sticker);
        cmd.Parameters.AddWithValue("@so", item.SortOrder);
        cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
        if (existingId > 0)
        {
            cmd.Parameters.AddWithValue("@id", existingId);
        }
        else
        {
            cmd.Parameters.AddWithValue("@sid", item.SyncId);
        }
        cmd.ExecuteNonQuery();
        return true;
    }

    private static bool ApplyRemoteBoardTask(SqliteConnection conn, SqliteTransaction tx, SyncBoardTaskDto item)
    {
        if (!CanApplyRemote(conn, tx, "board_tasks", item.SyncId, item.UpdatedAt, out long existingId))
        {
            return false;
        }
        if (item.IsDeleted)
        {
            ClearTombstone(conn, tx, "board_tasks", item.SyncId);
            if (existingId <= 0)
            {
                return false;
            }
            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'board_task' AND owner_id = @id;
                DELETE FROM board_tasks WHERE id = @id;
                """;
            del.Parameters.AddWithValue("@id", existingId);
            del.ExecuteNonQuery();
            return true;
        }

        long boardId;
        using (var bCmd = conn.CreateCommand())
        {
            bCmd.Transaction = tx;
            bCmd.CommandText = "SELECT id FROM boards WHERE sync_id = @bsid;";
            bCmd.Parameters.AddWithValue("@bsid", item.BoardSyncId);
            object? res = bCmd.ExecuteScalar();
            if (res is null)
            {
                return false;
            }
            boardId = (long)res;
        }

        ClearTombstone(conn, tx, "board_tasks", item.SyncId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = existingId > 0
            ? """
              UPDATE board_tasks
              SET board_id = @bid, title = @t, due_label = @d, is_urgent = @ur, is_done = @dn,
                  sort_order = @so, updated_at = @u, sync_dirty = 0
              WHERE id = @id;
              """
            : """
              INSERT INTO board_tasks (board_id, title, due_label, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
              VALUES (@bid, @t, @d, @ur, @dn, @so, @sid, @u, 0);
              """;
        cmd.Parameters.AddWithValue("@bid", boardId);
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@d", item.DueLabel);
        cmd.Parameters.AddWithValue("@ur", item.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", item.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@so", item.SortOrder);
        cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
        if (existingId > 0)
        {
            cmd.Parameters.AddWithValue("@id", existingId);
        }
        else
        {
            cmd.Parameters.AddWithValue("@sid", item.SyncId);
        }
        cmd.ExecuteNonQuery();
        return true;
    }

    private static bool ApplyRemoteWeekFocus(SqliteConnection conn, SqliteTransaction tx, SyncWeekFocusDto item)
    {
        if (!CanApplyRemote(conn, tx, "week_focus", item.SyncId, item.UpdatedAt, out long existingId))
        {
            return false;
        }
        if (item.IsDeleted)
        {
            ClearTombstone(conn, tx, "week_focus", item.SyncId);
            if (existingId <= 0)
            {
                return false;
            }
            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'week_focus' AND owner_id = @id;
                DELETE FROM week_focus WHERE id = @id;
                """;
            del.Parameters.AddWithValue("@id", existingId);
            del.ExecuteNonQuery();
            return true;
        }

        ClearTombstone(conn, tx, "week_focus", item.SyncId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = existingId > 0
            ? """
              UPDATE week_focus
              SET week_start_iso = @w, title = @t, is_urgent = @ur, is_done = @dn,
                  sort_order = @so, updated_at = @u, sync_dirty = 0
              WHERE id = @id;
              """
            : """
              INSERT INTO week_focus (week_start_iso, title, is_urgent, is_done, sort_order, sync_id, updated_at, sync_dirty)
              VALUES (@w, @t, @ur, @dn, @so, @sid, @u, 0);
              """;
        cmd.Parameters.AddWithValue("@w", item.WeekStartIso);
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@ur", item.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", item.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@so", item.SortOrder);
        cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
        if (existingId > 0)
        {
            cmd.Parameters.AddWithValue("@id", existingId);
        }
        else
        {
            cmd.Parameters.AddWithValue("@sid", item.SyncId);
        }
        cmd.ExecuteNonQuery();
        return true;
    }

    private static bool ApplyRemoteSlotTask(SqliteConnection conn, SqliteTransaction tx, SyncSlotTaskDto item)
    {
        if (!CanApplyRemote(conn, tx, "slot_tasks", item.SyncId, item.UpdatedAt, out long existingId))
        {
            return false;
        }
        if (item.IsDeleted)
        {
            ClearTombstone(conn, tx, "slot_tasks", item.SyncId);
            if (existingId <= 0)
            {
                return false;
            }
            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'slot_task' AND owner_id = @id;
                DELETE FROM slot_tasks WHERE id = @id;
                """;
            del.Parameters.AddWithValue("@id", existingId);
            del.ExecuteNonQuery();
            return true;
        }

        ClearTombstone(conn, tx, "slot_tasks", item.SyncId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = existingId > 0
            ? """
              UPDATE slot_tasks
              SET date_iso = @d, slot_index = @s, title = @t, sticker = @st, is_urgent = @ur, is_done = @dn,
                  start_minutes = @sm, end_minutes = @em, updated_at = @u, sync_dirty = 0
              WHERE id = @id;
              """
            : """
              INSERT INTO slot_tasks (date_iso, slot_index, title, sticker, is_urgent, is_done, start_minutes, end_minutes, sync_id, updated_at, sync_dirty)
              VALUES (@d, @s, @t, @st, @ur, @dn, @sm, @em, @sid, @u, 0);
              """;
        cmd.Parameters.AddWithValue("@d", item.DateIso);
        cmd.Parameters.AddWithValue("@s", Math.Clamp(item.SlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@st", item.Sticker);
        cmd.Parameters.AddWithValue("@ur", item.IsUrgent ? 1 : 0);
        cmd.Parameters.AddWithValue("@dn", item.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("@sm", item.StartMinutes.HasValue ? item.StartMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@em", item.EndMinutes.HasValue ? item.EndMinutes.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
        if (existingId > 0)
        {
            cmd.Parameters.AddWithValue("@id", existingId);
        }
        else
        {
            cmd.Parameters.AddWithValue("@sid", item.SyncId);
        }
        cmd.ExecuteNonQuery();
        return true;
    }

    private static bool ApplyRemoteClassItem(SqliteConnection conn, SqliteTransaction tx, SyncClassDto item)
    {
        if (!CanApplyRemote(conn, tx, "class_schedule", item.SyncId, item.UpdatedAt, out long existingId))
        {
            return false;
        }
        if (item.IsDeleted)
        {
            ClearTombstone(conn, tx, "class_schedule", item.SyncId);
            if (existingId <= 0)
            {
                return false;
            }
            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = """
                DELETE FROM task_attachments WHERE owner_kind = 'class_item' AND owner_id = @id;
                DELETE FROM class_schedule WHERE id = @id;
                """;
            del.Parameters.AddWithValue("@id", existingId);
            del.ExecuteNonQuery();
            return true;
        }

        ClearTombstone(conn, tx, "class_schedule", item.SyncId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = existingId > 0
            ? """
              UPDATE class_schedule
              SET day_of_week = @d, slot_index = @s, title = @t, room = @r, sticker = @st,
                  parity_rule = @p, shift_anchor_iso = @sa, shift_work_days = @sw, shift_off_days = @so,
                  is_enabled = @en, exact_date_iso = @ed, source = @src, teacher = @tch, time_label = @tl,
                  start_minutes = @sm, end_minutes = @em, updated_at = @u, sync_dirty = 0
              WHERE id = @id;
              """
            : """
              INSERT INTO class_schedule (
                  day_of_week, slot_index, title, room, sticker, parity_rule,
                  shift_anchor_iso, shift_work_days, shift_off_days, is_enabled,
                  exact_date_iso, source, teacher, time_label, start_minutes, end_minutes,
                  sync_id, updated_at, sync_dirty
              ) VALUES (
                  @d, @s, @t, @r, @st, @p, @sa, @sw, @so, @en,
                  @ed, @src, @tch, @tl, @sm, @em, @sid, @u, 0
              );
              """;
        cmd.Parameters.AddWithValue("@d", Math.Clamp(item.DayOfWeek, 0, 6));
        cmd.Parameters.AddWithValue("@s", Math.Clamp(item.SlotIndex, 0, 6));
        cmd.Parameters.AddWithValue("@t", item.Title);
        cmd.Parameters.AddWithValue("@r", item.Room);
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
        cmd.Parameters.AddWithValue("@u", item.UpdatedAt);
        if (existingId > 0)
        {
            cmd.Parameters.AddWithValue("@id", existingId);
        }
        else
        {
            cmd.Parameters.AddWithValue("@sid", item.SyncId);
        }
        cmd.ExecuteNonQuery();
        return true;
    }
}

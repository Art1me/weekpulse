import 'package:path/path.dart' as p;
import 'package:sqflite/sqflite.dart';

import '../models/entities.dart';
import '../services/recurrence_service.dart';

class LocalDb {
  LocalDb({this._factory, this._dbPath});

  final DatabaseFactory? _factory;
  final String? _dbPath;
  Database? _db;

  Future<Database> _database() async {
    if (_db != null && _db!.isOpen) return _db!;
    final factory = _factory ?? databaseFactory;
    final path = _dbPath ?? p.join(await factory.getDatabasesPath(), 'weekpulse_mobile.db');
    _db = await factory.openDatabase(
      path,
      options: OpenDatabaseOptions(
        version: 1,
        onCreate: (db, _) async {
          await db.execute('''
            CREATE TABLE boards (
              sync_id TEXT PRIMARY KEY,
              title TEXT NOT NULL,
              group_kind TEXT NOT NULL,
              sticker TEXT NOT NULL,
              sort_order INTEGER NOT NULL,
              updated_at TEXT NOT NULL,
              is_deleted INTEGER NOT NULL DEFAULT 0,
              sync_dirty INTEGER NOT NULL DEFAULT 1
            );
          ''');
          await db.execute('''
            CREATE TABLE board_tasks (
              sync_id TEXT PRIMARY KEY,
              board_sync_id TEXT NOT NULL,
              title TEXT NOT NULL,
              due_label TEXT NOT NULL,
              is_urgent INTEGER NOT NULL,
              is_done INTEGER NOT NULL,
              sort_order INTEGER NOT NULL,
              updated_at TEXT NOT NULL,
              is_deleted INTEGER NOT NULL DEFAULT 0,
              sync_dirty INTEGER NOT NULL DEFAULT 1
            );
          ''');
          await db.execute('''
            CREATE TABLE week_focus (
              sync_id TEXT PRIMARY KEY,
              week_start_iso TEXT NOT NULL,
              title TEXT NOT NULL,
              is_urgent INTEGER NOT NULL,
              is_done INTEGER NOT NULL,
              sort_order INTEGER NOT NULL,
              updated_at TEXT NOT NULL,
              is_deleted INTEGER NOT NULL DEFAULT 0,
              sync_dirty INTEGER NOT NULL DEFAULT 1
            );
          ''');
          await db.execute('''
            CREATE TABLE slot_tasks (
              sync_id TEXT PRIMARY KEY,
              date_iso TEXT NOT NULL,
              slot_index INTEGER NOT NULL,
              title TEXT NOT NULL,
              sticker TEXT NOT NULL,
              is_urgent INTEGER NOT NULL,
              is_done INTEGER NOT NULL,
              start_minutes INTEGER NULL,
              end_minutes INTEGER NULL,
              updated_at TEXT NOT NULL,
              is_deleted INTEGER NOT NULL DEFAULT 0,
              sync_dirty INTEGER NOT NULL DEFAULT 1
            );
          ''');
          await db.execute('''
            CREATE TABLE class_schedule (
              sync_id TEXT PRIMARY KEY,
              day_of_week INTEGER NOT NULL,
              slot_index INTEGER NOT NULL,
              title TEXT NOT NULL,
              room TEXT NOT NULL,
              sticker TEXT NOT NULL,
              parity_rule TEXT NOT NULL,
              shift_anchor_iso TEXT NULL,
              shift_work_days INTEGER NOT NULL,
              shift_off_days INTEGER NOT NULL,
              is_enabled INTEGER NOT NULL,
              exact_date_iso TEXT NULL,
              source TEXT NOT NULL,
              teacher TEXT NOT NULL,
              time_label TEXT NOT NULL,
              start_minutes INTEGER NULL,
              end_minutes INTEGER NULL,
              updated_at TEXT NOT NULL,
              is_deleted INTEGER NOT NULL DEFAULT 0,
              sync_dirty INTEGER NOT NULL DEFAULT 1
            );
          ''');
        },
      ),
    );
    return _db!;
  }

  Future<void> close() async {
    if (_db != null && _db!.isOpen) {
      await _db!.close();
    }
    _db = null;
  }

  Future<List<BoardItem>> getBoards() async {
    final db = await _database();
    final rows = await db.query(
      'boards',
      where: 'is_deleted = 0',
      orderBy: 'sort_order ASC',
    );
    return rows.map(BoardItem.fromJson).toList();
  }

  Future<List<BoardTaskItem>> getBoardTasks() async {
    final db = await _database();
    final rows = await db.query(
      'board_tasks',
      where: 'is_deleted = 0',
      orderBy: 'is_done ASC, sort_order ASC',
    );
    return rows.map(BoardTaskItem.fromJson).toList();
  }

  Future<List<WeekFocusItem>> getWeekFocus() async {
    final db = await _database();
    final rows = await db.query(
      'week_focus',
      where: 'is_deleted = 0',
      orderBy: 'is_done ASC, sort_order ASC',
    );
    return rows.map(WeekFocusItem.fromJson).toList();
  }

  Future<List<SlotTaskItem>> getSlotTasks() async {
    final db = await _database();
    final rows = await db.query(
      'slot_tasks',
      where: 'is_deleted = 0',
      orderBy: 'date_iso ASC, COALESCE(start_minutes, slot_index * 100) ASC',
    );
    return rows.map(SlotTaskItem.fromJson).toList();
  }

  Future<List<ClassScheduleItem>> getClassSchedule() async {
    final db = await _database();
    final rows = await db.query(
      'class_schedule',
      where: 'is_deleted = 0',
      orderBy: 'day_of_week ASC, slot_index ASC',
    );
    return rows.map(ClassScheduleItem.fromJson).toList();
  }

  Future<void> upsertBoard(BoardItem item, {bool dirty = true}) async {
    final db = await _database();
    await _putBoard(db, item, dirty: dirty);
  }

  Future<void> upsertBoardTask(BoardTaskItem item, {bool dirty = true}) async {
    final db = await _database();
    await _putBoardTask(db, item, dirty: dirty);
  }

  Future<void> upsertWeekFocus(WeekFocusItem item, {bool dirty = true}) async {
    final db = await _database();
    await _putWeekFocus(db, item, dirty: dirty);
  }

  Future<void> upsertSlotTask(SlotTaskItem item, {bool dirty = true}) async {
    final db = await _database();
    await _putSlotTask(db, item, dirty: dirty);
  }

  Future<void> upsertClassItem(ClassScheduleItem item, {bool dirty = true}) async {
    final db = await _database();
    await _putClassItem(db, item, dirty: dirty);
  }

  Future<void> softDeleteBoardAndTasks(BoardItem board) async {
    final db = await _database();
    await db.transaction((txn) async {
      final childRows = await txn.query(
        'board_tasks',
        where: 'board_sync_id = ? AND is_deleted = 0',
        whereArgs: [board.syncId],
      );
      for (final row in childRows) {
        final task = BoardTaskItem.fromJson(row);
        await _putBoardTask(
          txn,
          task.copyWith(isDeleted: true, updatedAt: RecurrenceService.nextUtcIso(task.updatedAt)),
          dirty: true,
        );
      }
      await _putBoard(
        txn,
        board.copyWith(isDeleted: true, updatedAt: RecurrenceService.nextUtcIso(board.updatedAt)),
        dirty: true,
      );
    });
  }

  Future<void> seedStarterDataIfEmpty() async {
    final db = await _database();
    final count = Sqflite.firstIntValue(
          await db.rawQuery('SELECT COUNT(*) FROM boards WHERE is_deleted = 0'),
        ) ??
        0;
    if (count > 0) return;

    final b1 = RecurrenceService.nextUtcIso();
    final b2 = RecurrenceService.nextUtcIso(b1);
    final b3 = RecurrenceService.nextUtcIso(b2);
    await db.transaction((txn) async {
      await _putBoard(
        txn,
        BoardItem(syncId: 'seed-board-study', title: 'Учёба', groupKind: 'study', sticker: 'mint', sortOrder: 10, updatedAt: b1),
        dirty: true,
      );
      await _putBoard(
        txn,
        BoardItem(syncId: 'seed-board-work', title: 'Работа', groupKind: 'work', sticker: 'coral', sortOrder: 20, updatedAt: b2),
        dirty: true,
      );
      await _putBoard(
        txn,
        BoardItem(syncId: 'seed-board-life', title: 'Личные дела', groupKind: 'life', sticker: 'lavender', sortOrder: 30, updatedAt: b3),
        dirty: true,
      );
    });
  }

  Future<void> clearAllSyncedTables() async {
    final db = await _database();
    await db.transaction((txn) async {
      for (final table in const ['boards', 'board_tasks', 'week_focus', 'slot_tasks', 'class_schedule']) {
        await txn.delete(table);
      }
    });
  }

  Future<void> markAllActiveDirty() async {
    final db = await _database();
    await db.transaction((txn) async {
      for (final table in const ['boards', 'board_tasks', 'week_focus', 'slot_tasks', 'class_schedule']) {
        await txn.rawUpdate('UPDATE $table SET sync_dirty = 1 WHERE is_deleted = 0');
      }
    });
  }

  Future<int> countPendingChanges() async {
    final db = await _database();
    var total = 0;
    for (final table in const ['boards', 'board_tasks', 'week_focus', 'slot_tasks', 'class_schedule']) {
      final c = Sqflite.firstIntValue(
            await db.rawQuery('SELECT COUNT(*) FROM $table WHERE sync_dirty = 1'),
          ) ??
          0;
      total += c;
    }
    return total;
  }

  Future<SyncChanges> exportPendingChanges() async {
    final db = await _database();
    final boards = (await db.query('boards', where: 'sync_dirty = 1')).map(BoardItem.fromJson).toList();
    final boardTasks = (await db.query('board_tasks', where: 'sync_dirty = 1')).map(BoardTaskItem.fromJson).toList();
    final weekFocus = (await db.query('week_focus', where: 'sync_dirty = 1')).map(WeekFocusItem.fromJson).toList();
    final slotTasks = (await db.query('slot_tasks', where: 'sync_dirty = 1')).map(SlotTaskItem.fromJson).toList();
    final classes = (await db.query('class_schedule', where: 'sync_dirty = 1')).map(ClassScheduleItem.fromJson).toList();
    return SyncChanges(
      boards: boards,
      boardTasks: boardTasks,
      weekFocus: weekFocus,
      slotTasks: slotTasks,
      classSchedule: classes,
    );
  }

  Future<bool> ackAndMergeSyncResponse(SyncChanges sent, SyncResponse response) async {
    final db = await _database();
    var changedLocal = false;

    await db.transaction((txn) async {
      Future<void> ack(String table, List<({String id, String ts})> items) async {
        for (final it in items) {
          await txn.rawUpdate(
            'UPDATE $table SET sync_dirty = 0 WHERE sync_id = ? AND updated_at = ?',
            [it.id, it.ts],
          );
        }
      }

      await ack('boards', sent.boards.map((e) => (id: e.syncId, ts: e.updatedAt)).toList());
      await ack('board_tasks', sent.boardTasks.map((e) => (id: e.syncId, ts: e.updatedAt)).toList());
      await ack('week_focus', sent.weekFocus.map((e) => (id: e.syncId, ts: e.updatedAt)).toList());
      await ack('slot_tasks', sent.slotTasks.map((e) => (id: e.syncId, ts: e.updatedAt)).toList());
      await ack('class_schedule', sent.classSchedule.map((e) => (id: e.syncId, ts: e.updatedAt)).toList());

      for (final b in response.changes.boards) {
        if (await _canApplyRemote(txn, 'boards', b.syncId, b.updatedAt)) {
          await _putBoard(txn, b, dirty: false);
          changedLocal = true;
        }
      }
      for (final bt in response.changes.boardTasks) {
        if (await _canApplyRemote(txn, 'board_tasks', bt.syncId, bt.updatedAt)) {
          await _putBoardTask(txn, bt, dirty: false);
          changedLocal = true;
        }
      }
      for (final wf in response.changes.weekFocus) {
        if (await _canApplyRemote(txn, 'week_focus', wf.syncId, wf.updatedAt)) {
          await _putWeekFocus(txn, wf, dirty: false);
          changedLocal = true;
        }
      }
      for (final st in response.changes.slotTasks) {
        if (await _canApplyRemote(txn, 'slot_tasks', st.syncId, st.updatedAt)) {
          await _putSlotTask(txn, st, dirty: false);
          changedLocal = true;
        }
      }
      for (final cl in response.changes.classSchedule) {
        if (await _canApplyRemote(txn, 'class_schedule', cl.syncId, cl.updatedAt)) {
          await _putClassItem(txn, cl, dirty: false);
          changedLocal = true;
        }
      }
    });

    return changedLocal;
  }

  Future<bool> _canApplyRemote(
    DatabaseExecutor db,
    String table,
    String syncId,
    String remoteUpdatedAt,
  ) async {
    final rows = await db.query(
      table,
      columns: ['updated_at', 'sync_dirty'],
      where: 'sync_id = ?',
      whereArgs: [syncId],
    );
    if (rows.isEmpty) return true;
    final localUpdated = rows.first['updated_at'] as String? ?? '';
    final localDirty = (rows.first['sync_dirty'] as num?)?.toInt() ?? 0;
    final cmp = RecurrenceService.compareIsoUtc(remoteUpdatedAt, localUpdated);
    if (cmp < 0) return false;
    if (cmp == 0 && localDirty == 0) return false;
    return true;
  }

  Future<void> _putBoard(DatabaseExecutor db, BoardItem item, {required bool dirty}) async {
    await db.insert(
      'boards',
      {
        'sync_id': item.syncId,
        'title': item.title,
        'group_kind': item.groupKind,
        'sticker': item.sticker,
        'sort_order': item.sortOrder,
        'updated_at': item.updatedAt,
        'is_deleted': item.isDeleted ? 1 : 0,
        'sync_dirty': dirty ? 1 : 0,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> _putBoardTask(DatabaseExecutor db, BoardTaskItem item, {required bool dirty}) async {
    await db.insert(
      'board_tasks',
      {
        'sync_id': item.syncId,
        'board_sync_id': item.boardSyncId,
        'title': item.title,
        'due_label': item.dueLabel,
        'is_urgent': item.isUrgent ? 1 : 0,
        'is_done': item.isDone ? 1 : 0,
        'sort_order': item.sortOrder,
        'updated_at': item.updatedAt,
        'is_deleted': item.isDeleted ? 1 : 0,
        'sync_dirty': dirty ? 1 : 0,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> _putWeekFocus(DatabaseExecutor db, WeekFocusItem item, {required bool dirty}) async {
    await db.insert(
      'week_focus',
      {
        'sync_id': item.syncId,
        'week_start_iso': item.weekStartIso,
        'title': item.title,
        'is_urgent': item.isUrgent ? 1 : 0,
        'is_done': item.isDone ? 1 : 0,
        'sort_order': item.sortOrder,
        'updated_at': item.updatedAt,
        'is_deleted': item.isDeleted ? 1 : 0,
        'sync_dirty': dirty ? 1 : 0,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> _putSlotTask(DatabaseExecutor db, SlotTaskItem item, {required bool dirty}) async {
    await db.insert(
      'slot_tasks',
      {
        'sync_id': item.syncId,
        'date_iso': item.dateIso,
        'slot_index': item.slotIndex,
        'title': item.title,
        'sticker': item.sticker,
        'is_urgent': item.isUrgent ? 1 : 0,
        'is_done': item.isDone ? 1 : 0,
        'start_minutes': item.startMinutes,
        'end_minutes': item.endMinutes,
        'updated_at': item.updatedAt,
        'is_deleted': item.isDeleted ? 1 : 0,
        'sync_dirty': dirty ? 1 : 0,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> _putClassItem(DatabaseExecutor db, ClassScheduleItem item, {required bool dirty}) async {
    await db.insert(
      'class_schedule',
      {
        'sync_id': item.syncId,
        'day_of_week': item.dayOfWeek,
        'slot_index': item.slotIndex,
        'title': item.title,
        'room': item.room,
        'sticker': item.sticker,
        'parity_rule': item.parityRule,
        'shift_anchor_iso': item.shiftAnchorIso,
        'shift_work_days': item.shiftWorkDays,
        'shift_off_days': item.shiftOffDays,
        'is_enabled': item.isEnabled ? 1 : 0,
        'exact_date_iso': item.exactDateIso,
        'source': item.source,
        'teacher': item.teacher,
        'time_label': item.timeLabel,
        'start_minutes': item.startMinutes,
        'end_minutes': item.endMinutes,
        'updated_at': item.updatedAt,
        'is_deleted': item.isDeleted ? 1 : 0,
        'sync_dirty': dirty ? 1 : 0,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }
}

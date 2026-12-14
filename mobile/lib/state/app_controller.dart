import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:uuid/uuid.dart';

import '../data/local_db.dart';
import '../models/entities.dart';
import '../services/recurrence_service.dart';
import '../services/sync_service.dart';

class AppController extends ChangeNotifier {
  AppController({
    required this._db,
    required this._syncService,
    this._enableBackgroundTimers = true,
  });

  static const _uuid = Uuid();

  final LocalDb _db;
  final SyncService _syncService;
  final bool _enableBackgroundTimers;

  SharedPreferences? _prefs;
  bool _initialized = false;
  bool _disposed = false;

  String _themeMode = 'dark';
  SyncConfig _syncConfig = const SyncConfig();
  DateTime _parityAnchorMonday = DateTime(2026, 12, 14);
  bool _parityAnchorIsEven = true;

  List<BoardItem> _boards = [];
  List<BoardTaskItem> _boardTasks = [];
  List<WeekFocusItem> _weekFocus = [];
  List<SlotTaskItem> _slotTasks = [];
  List<ClassScheduleItem> _classSchedule = [];

  bool _isSyncing = false;
  bool _pendingSyncRerun = false;
  String? _lastSyncError;
  int _pendingCount = 0;

  Timer? _debounceTimer;
  Timer? _pollTimer;

  bool get isInitialized => _initialized;
  bool get isDarkTheme => _themeMode == 'dark';
  String get themeMode => _themeMode;
  SyncConfig get syncConfig => _syncConfig;
  bool get shouldShowFirstLaunchAuth => !_syncConfig.isSignedIn && !_syncConfig.authPromptSeen;

  DateTime get parityAnchorMonday => _parityAnchorMonday;
  bool get parityAnchorIsEven => _parityAnchorIsEven;

  List<BoardItem> get boards => List.unmodifiable(_boards);
  List<BoardTaskItem> get boardTasks => List.unmodifiable(_boardTasks);
  List<WeekFocusItem> get weekFocus => List.unmodifiable(_weekFocus);
  List<SlotTaskItem> get slotTasks => List.unmodifiable(_slotTasks);
  List<ClassScheduleItem> get classSchedule => List.unmodifiable(_classSchedule);

  bool get isSyncing => _isSyncing;
  String? get lastSyncError => _lastSyncError;
  int get pendingCount => _pendingCount;

  Future<void> init() async {
    _prefs = await SharedPreferences.getInstance();
    _themeMode = _prefs!.getString('wp_theme') ?? 'dark';
    _syncConfig = SyncConfig(
      serverUrl: _prefs!.getString('wp_server_url') ?? ScheduleDefaults.defaultServerUrl,
      username: _prefs!.getString('wp_username') ?? '',
      token: _prefs!.getString('wp_token') ?? '',
      cursor: _prefs!.getInt('wp_cursor') ?? 0,
      lastSyncIso: _prefs!.getString('wp_last_sync_iso') ?? '',
      authPromptSeen: _prefs!.getBool('wp_auth_prompt_seen') ?? false,
    );

    final anchorIso = _prefs!.getString('wp_parity_anchor_monday') ?? '2026-12-14';
    _parityAnchorMonday = RecurrenceService.parseIsoDate(anchorIso);
    _parityAnchorIsEven = _prefs!.getBool('wp_parity_anchor_even') ?? true;

    await _reloadFromDb();
    _initialized = true;
    notifyListeners();

    if (_enableBackgroundTimers) {
      _pollTimer = Timer.periodic(const Duration(seconds: 45), (_) {
        if (_syncConfig.isSignedIn) {
          syncNow();
        }
      });
    }

    if (_syncConfig.isSignedIn) {
      unawaited(syncNow());
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _debounceTimer?.cancel();
    _pollTimer?.cancel();
    super.dispose();
  }

  Future<void> _reloadFromDb() async {
    _boards = await _db.getBoards();
    _boardTasks = await _db.getBoardTasks();
    _weekFocus = await _db.getWeekFocus();
    _slotTasks = await _db.getSlotTasks();
    _classSchedule = await _db.getClassSchedule();
    _pendingCount = await _db.countPendingChanges();
  }

  Future<void> _saveSyncPrefs(SyncConfig cfg) async {
    _syncConfig = cfg;
    final prefs = _prefs ??= await SharedPreferences.getInstance();
    await prefs.setString('wp_server_url', cfg.serverUrl);
    await prefs.setString('wp_username', cfg.username);
    await prefs.setString('wp_token', cfg.token);
    await prefs.setInt('wp_cursor', cfg.cursor);
    await prefs.setString('wp_last_sync_iso', cfg.lastSyncIso);
    await prefs.setBool('wp_auth_prompt_seen', cfg.authPromptSeen);
  }

  Future<void> setThemeMode(String mode) async {
    _themeMode = mode == 'light' ? 'light' : 'dark';
    final prefs = _prefs ??= await SharedPreferences.getInstance();
    await prefs.setString('wp_theme', _themeMode);
    notifyListeners();
  }

  Future<void> toggleTheme() => setThemeMode(isDarkTheme ? 'light' : 'dark');

  String getWeekParity(DateTime date) =>
      RecurrenceService.getWeekParity(date, _parityAnchorMonday, _parityAnchorIsEven);

  Future<void> flipCurrentWeekParity() async {
    final curMon = RecurrenceService.mondayOfWeek(DateTime.now());
    final currentlyEven = getWeekParity(curMon) == 'even';
    _parityAnchorMonday = curMon;
    _parityAnchorIsEven = !currentlyEven;
    final prefs = _prefs ??= await SharedPreferences.getInstance();
    await prefs.setString('wp_parity_anchor_monday', RecurrenceService.toIsoDate(curMon));
    await prefs.setBool('wp_parity_anchor_even', _parityAnchorIsEven);
    notifyListeners();
  }

  Future<void> continueOffline(String rawServerUrl) async {
    var serverUrl = _syncConfig.serverUrl;
    if (rawServerUrl.trim().isNotEmpty) {
      try {
        serverUrl = SyncService.normalizeServerUrl(rawServerUrl);
      } catch (_) {
        // Keep previous valid server URL if skipped with invalid custom input
      }
    }
    await _saveSyncPrefs(_syncConfig.copyWith(serverUrl: serverUrl, authPromptSeen: true));
    await _db.seedStarterDataIfEmpty();
    await _reloadFromDb();
    notifyListeners();
  }

  Future<void> authenticate({
    required String serverUrl,
    required String username,
    required String password,
    required bool isRegister,
  }) async {
    final previousUser = _syncConfig.username.trim();
    final res = isRegister
        ? await _syncService.register(serverUrl, username, password)
        : await _syncService.login(serverUrl, username, password);

    if (previousUser.isNotEmpty && previousUser.toLowerCase() != res.username.toLowerCase()) {
      await _db.clearAllSyncedTables();
    } else {
      await _db.markAllActiveDirty();
    }

    await _saveSyncPrefs(
      SyncConfig(
        serverUrl: res.serverUrl,
        username: res.username,
        token: res.token,
        cursor: 0,
        lastSyncIso: '',
        authPromptSeen: true,
      ),
    );
    _lastSyncError = null;
    await _reloadFromDb();
    notifyListeners();

    await syncNow(throwOnError: false);
  }

  Future<void> updateServerUrl(String rawUrl) async {
    final normalized = SyncService.normalizeServerUrl(rawUrl);
    await _saveSyncPrefs(_syncConfig.copyWith(serverUrl: normalized));
    notifyListeners();
  }

  Future<void> logout() async {
    await _syncService.logout(_syncConfig);
    await _saveSyncPrefs(
      _syncConfig.copyWith(
        username: '',
        token: '',
        cursor: 0,
        lastSyncIso: '',
        authPromptSeen: true,
      ),
    );
    _lastSyncError = null;
    _pendingCount = await _db.countPendingChanges();
    notifyListeners();
  }

  void _scheduleSync() {
    if (_disposed || !_syncConfig.isSignedIn || !_enableBackgroundTimers) return;
    _debounceTimer?.cancel();
    _debounceTimer = Timer(const Duration(milliseconds: 1100), () {
      if (!_disposed && _syncConfig.isSignedIn) {
        syncNow();
      }
    });
  }

  Future<void> syncNow({bool throwOnError = false}) async {
    if (_disposed || !_syncConfig.isSignedIn) return;
    if (_isSyncing) {
      _pendingSyncRerun = true;
      return;
    }

    _isSyncing = true;
    _lastSyncError = null;
    notifyListeners();

    try {
      final pending = await _db.exportPendingChanges();
      final resp = await _syncService.sync(_syncConfig, pending);
      await _db.ackAndMergeSyncResponse(pending, resp);
      await _saveSyncPrefs(
        _syncConfig.copyWith(
          cursor: resp.newCursor,
          lastSyncIso: DateTime.now().toIso8601String(),
        ),
      );
      await _reloadFromDb();
    } on SessionExpiredException catch (e) {
      _lastSyncError = e.message;
      await _saveSyncPrefs(
        _syncConfig.copyWith(token: '', cursor: 0),
      );
      await _db.markAllActiveDirty();
      await _reloadFromDb();
      if (throwOnError) rethrow;
    } catch (e) {
      _lastSyncError = e.toString();
      _pendingCount = await _db.countPendingChanges();
      if (throwOnError) rethrow;
    } finally {
      _isSyncing = false;
      if (!_disposed) {
        notifyListeners();
      }
      if (_pendingSyncRerun && !_disposed && _syncConfig.isSignedIn) {
        _pendingSyncRerun = false;
        unawaited(syncNow());
      }
    }
  }

  // --- Mutations ---

  Future<void> saveSlotTask({
    SlotTaskItem? existing,
    required String dateIso,
    required String title,
    required int startMinutes,
    required int endMinutes,
    required String sticker,
    required bool isUrgent,
  }) async {
    final cleanTitle = title.trim();
    if (cleanTitle.isEmpty) return;

    final item = SlotTaskItem(
      syncId: existing?.syncId ?? _uuid.v4(),
      dateIso: dateIso,
      slotIndex: RecurrenceService.mapMinutesToSlot(startMinutes),
      title: cleanTitle,
      sticker: sticker,
      isUrgent: isUrgent,
      isDone: existing?.isDone ?? false,
      startMinutes: startMinutes,
      endMinutes: endMinutes > startMinutes ? endMinutes : (startMinutes + 30).clamp(1, 1439),
      updatedAt: RecurrenceService.nextUtcIso(existing?.updatedAt),
      isDeleted: false,
    );
    await _db.upsertSlotTask(item);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> toggleSlotTaskDone(SlotTaskItem item) async {
    await _db.upsertSlotTask(
      item.copyWith(
        isDone: !item.isDone,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> deleteSlotTask(SlotTaskItem item) async {
    await _db.upsertSlotTask(
      item.copyWith(
        isDeleted: true,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> addWeekFocus({
    required String weekStartIso,
    required String title,
    bool isUrgent = false,
  }) async {
    final clean = title.trim();
    if (clean.isEmpty) return;
    final item = WeekFocusItem(
      syncId: _uuid.v4(),
      weekStartIso: weekStartIso,
      title: clean,
      isUrgent: isUrgent,
      isDone: false,
      sortOrder: (_weekFocus.length + 1) * 10,
      updatedAt: RecurrenceService.nextUtcIso(),
    );
    await _db.upsertWeekFocus(item);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> toggleWeekFocusDone(WeekFocusItem item) async {
    await _db.upsertWeekFocus(
      item.copyWith(
        isDone: !item.isDone,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> toggleWeekFocusUrgent(WeekFocusItem item) async {
    await _db.upsertWeekFocus(
      item.copyWith(
        isUrgent: !item.isUrgent,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> deleteWeekFocus(WeekFocusItem item) async {
    await _db.upsertWeekFocus(
      item.copyWith(
        isDeleted: true,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> createBoard({
    required String title,
    required String groupKind,
    required String sticker,
  }) async {
    final clean = title.trim();
    if (clean.isEmpty) return;
    final item = BoardItem(
      syncId: _uuid.v4(),
      title: clean,
      groupKind: groupKind,
      sticker: sticker,
      sortOrder: (_boards.length + 1) * 10,
      updatedAt: RecurrenceService.nextUtcIso(),
    );
    await _db.upsertBoard(item);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> deleteBoard(BoardItem board) async {
    await _db.softDeleteBoardAndTasks(board);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> addBoardTask({
    required String boardSyncId,
    required String title,
    String dueLabel = '',
    bool isUrgent = false,
  }) async {
    final clean = title.trim();
    if (clean.isEmpty) return;
    final item = BoardTaskItem(
      syncId: _uuid.v4(),
      boardSyncId: boardSyncId,
      title: clean,
      dueLabel: dueLabel.trim(),
      isUrgent: isUrgent,
      isDone: false,
      sortOrder: (_boardTasks.length + 1) * 10,
      updatedAt: RecurrenceService.nextUtcIso(),
    );
    await _db.upsertBoardTask(item);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> toggleBoardTaskDone(BoardTaskItem item) async {
    await _db.upsertBoardTask(
      item.copyWith(
        isDone: !item.isDone,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> toggleBoardTaskUrgent(BoardTaskItem item) async {
    await _db.upsertBoardTask(
      item.copyWith(
        isUrgent: !item.isUrgent,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> deleteBoardTask(BoardTaskItem item) async {
    await _db.upsertBoardTask(
      item.copyWith(
        isDeleted: true,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> sendBoardTaskToWeekFocus(BoardTaskItem task) async {
    final curMon = RecurrenceService.toIsoDate(RecurrenceService.mondayOfWeek(DateTime.now()));
    await addWeekFocus(weekStartIso: curMon, title: task.title, isUrgent: task.isUrgent);
  }

  Future<void> saveClassItem({
    ClassScheduleItem? existing,
    required String title,
    required int dayOfWeek,
    required String parityRule,
    required int startMinutes,
    required int endMinutes,
    required String room,
    required String teacher,
    required String sticker,
  }) async {
    final clean = title.trim();
    if (clean.isEmpty) return;
    final safeEnd = endMinutes > startMinutes ? endMinutes : (startMinutes + 45).clamp(1, 1439);
    final item = ClassScheduleItem(
      syncId: existing?.syncId ?? _uuid.v4(),
      dayOfWeek: dayOfWeek.clamp(0, 6),
      slotIndex: RecurrenceService.mapMinutesToSlot(startMinutes),
      title: clean,
      room: room.trim(),
      sticker: sticker,
      parityRule: parityRule,
      shiftAnchorIso: existing?.shiftAnchorIso,
      shiftWorkDays: existing?.shiftWorkDays ?? 2,
      shiftOffDays: existing?.shiftOffDays ?? 2,
      isEnabled: existing?.isEnabled ?? true,
      exactDateIso: existing?.exactDateIso,
      source: existing?.source ?? 'manual',
      teacher: teacher.trim(),
      timeLabel: RecurrenceService.formatTimeRange(startMinutes, safeEnd),
      startMinutes: startMinutes,
      endMinutes: safeEnd,
      updatedAt: RecurrenceService.nextUtcIso(existing?.updatedAt),
      isDeleted: false,
    );
    await _db.upsertClassItem(item);
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }

  Future<void> deleteClassItem(ClassScheduleItem item) async {
    await _db.upsertClassItem(
      item.copyWith(
        isDeleted: true,
        updatedAt: RecurrenceService.nextUtcIso(item.updatedAt),
      ),
    );
    await _reloadFromDb();
    notifyListeners();
    _scheduleSync();
  }
}

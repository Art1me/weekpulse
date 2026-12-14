import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:material_ui/material_ui.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:weekpulse_mobile/data/local_db.dart';
import 'package:weekpulse_mobile/main.dart';
import 'package:weekpulse_mobile/models/entities.dart';
import 'package:weekpulse_mobile/services/recurrence_service.dart';
import 'package:weekpulse_mobile/services/sync_service.dart';
import 'package:weekpulse_mobile/state/app_controller.dart';

class _InMemoryLocalDb extends LocalDb {
  final List<BoardItem> _boards = [];
  final List<BoardTaskItem> _boardTasks = [];
  final List<WeekFocusItem> _weekFocus = [];
  final List<SlotTaskItem> _slotTasks = [];
  final List<ClassScheduleItem> _classes = [];

  @override
  Future<List<BoardItem>> getBoards() async => _boards.where((b) => !b.isDeleted).toList();

  @override
  Future<List<BoardTaskItem>> getBoardTasks() async =>
      _boardTasks.where((t) => !t.isDeleted).toList();

  @override
  Future<List<WeekFocusItem>> getWeekFocus() async =>
      _weekFocus.where((f) => !f.isDeleted).toList();

  @override
  Future<List<SlotTaskItem>> getSlotTasks() async =>
      _slotTasks.where((s) => !s.isDeleted).toList();

  @override
  Future<List<ClassScheduleItem>> getClassSchedule() async =>
      _classes.where((c) => !c.isDeleted).toList();

  @override
  Future<void> seedStarterDataIfEmpty() async {
    if (_boards.any((b) => !b.isDeleted)) return;
    final now = RecurrenceService.nextUtcIso();
    _boards.addAll([
      BoardItem(syncId: 'seed-1', title: 'Учёба', groupKind: 'study', sticker: 'mint', sortOrder: 10, updatedAt: now),
      BoardItem(syncId: 'seed-2', title: 'Работа', groupKind: 'work', sticker: 'coral', sortOrder: 20, updatedAt: now),
      BoardItem(syncId: 'seed-3', title: 'Личные дела', groupKind: 'life', sticker: 'lavender', sortOrder: 30, updatedAt: now),
    ]);
  }

  @override
  Future<int> countPendingChanges() async => 0;

  @override
  Future<void> close() async {}
}

void main() {
  testWidgets('First launch shows AuthScreen and skipping offline opens HomeShell', (tester) async {
    SharedPreferences.setMockInitialValues({});
    final db = _InMemoryLocalDb();
    final ctrl = AppController(
      db: db,
      syncService: SyncService(client: MockClient((_) async => http.Response('{}', 200))),
      enableBackgroundTimers: false,
    );
    await ctrl.init();

    await tester.pumpWidget(WeekPulseApp(controller: ctrl));
    await tester.pumpAndSettle();

    expect(find.text('Добро пожаловать в WeekPulse'), findsOneWidget);
    expect(find.text('Продолжить локально без аккаунта'), findsOneWidget);
    expect(find.textContaining('192.168.31.217'), findsNothing);
    expect(find.textContaining('Сервер'), findsNothing);

    await tester.ensureVisible(find.text('Продолжить локально без аккаунта'));
    await tester.tap(find.text('Продолжить локально без аккаунта'));
    await tester.pumpAndSettle();

    expect(find.text('WeekPulse'), findsOneWidget);
    expect(find.text('Доски'), findsOneWidget);
    expect(find.text('Профиль'), findsOneWidget);

    await tester.tap(find.text('Доски'));
    await tester.pumpAndSettle();

    expect(find.text('Учёба'), findsAtLeastNWidgets(2));
    expect(find.text('Работа'), findsAtLeastNWidgets(2));
    expect(find.text('Личные дела'), findsOneWidget);

    await tester.tap(find.text('Профиль'));
    await tester.pumpAndSettle();

    expect(find.text('Войти или создать аккаунт'), findsOneWidget);
    expect(find.textContaining('192.168.31.217'), findsNothing);
    expect(find.textContaining('Сервер'), findsNothing);

    await tester.pumpWidget(const SizedBox.shrink());
    ctrl.dispose();
  });
}

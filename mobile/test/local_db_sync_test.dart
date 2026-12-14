import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart';
import 'package:weekpulse_mobile/data/local_db.dart';
import 'package:weekpulse_mobile/models/entities.dart';
import 'package:weekpulse_mobile/services/recurrence_service.dart';
import 'package:weekpulse_mobile/services/sync_service.dart';
import 'package:weekpulse_mobile/state/app_controller.dart';

void main() {
  sqfliteFfiInit();

  late LocalDb db;

  setUp(() {
    SharedPreferences.setMockInitialValues({});
    db = LocalDb(factory: databaseFactoryFfi, dbPath: inMemoryDatabasePath);
  });

  tearDown(() async {
    await db.close();
  });

  test('LocalDb exports dirty records, acks exact timestamp, and merges remote LWW', () async {
    final tLocal = RecurrenceService.nextUtcIso();
    await db.upsertWeekFocus(
      WeekFocusItem(
        syncId: 'wf-1',
        weekStartIso: '2026-12-14',
        title: 'Сдать лабораторную',
        updatedAt: tLocal,
      ),
    );

    final pending = await db.exportPendingChanges();
    expect(pending.weekFocus.length, 1);

    final response = SyncResponse(
      newCursor: 15,
      changes: SyncChanges(
        weekFocus: [
          WeekFocusItem(
            syncId: 'wf-2',
            weekStartIso: '2026-12-14',
            title: 'С десктопа',
            isUrgent: true,
            updatedAt: '2099-01-01T00:00:00Z',
          ),
          WeekFocusItem(
            syncId: 'wf-1',
            weekStartIso: '2026-12-14',
            title: 'Устаревшая версия',
            updatedAt: '2020-01-01T00:00:00Z',
          ),
        ],
      ),
    );

    final changed = await db.ackAndMergeSyncResponse(pending, response);
    expect(changed, isTrue);

    final remainingPending = await db.exportPendingChanges();
    expect(remainingPending.isEmpty, isTrue);

    final list = await db.getWeekFocus();
    expect(list.firstWhere((e) => e.syncId == 'wf-1').title, 'Сдать лабораторную');
    expect(list.firstWhere((e) => e.syncId == 'wf-2').title, 'С десктопа');
  });

  test('AppController authenticates, syncs, and clears token on 401', () async {
    var force401 = false;
    http.Response utf8Json(Object payload, int code) => http.Response.bytes(
          utf8.encode(jsonEncode(payload)),
          code,
          headers: {'content-type': 'application/json'},
        );

    final mockClient = MockClient((req) async {
      if (req.url.path == '/api/weekpulse/auth/register') {
        return utf8Json({'username': 'aruchimo', 'token': 'tok-mob'}, 200);
      }
      if (req.url.path == '/api/weekpulse/sync') {
        if (force401) {
          return utf8Json({'detail': 'Expired'}, 401);
        }
        return utf8Json(
          {
            'new_cursor': 7,
            'changes': {
              'boards': [
                {
                  'sync_id': 'b-cloud',
                  'title': 'Облачная доска',
                  'group_kind': 'study',
                  'sticker': 'sky',
                  'sort_order': 10,
                  'updated_at': '2099-01-01T10:00:00Z',
                  'is_deleted': false,
                }
              ],
              'board_tasks': [],
              'week_focus': [],
              'slot_tasks': [],
              'class_schedule': [],
            },
          },
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final ctrl = AppController(
      db: db,
      syncService: SyncService(client: mockClient),
      enableBackgroundTimers: false,
    );
    await ctrl.init();
    expect(ctrl.shouldShowFirstLaunchAuth, isTrue);

    await ctrl.authenticate(
      serverUrl: '192.168.31.217:8443',
      username: 'aruchimo',
      password: 'password123',
      isRegister: true,
    );

    expect(ctrl.lastSyncError, isNull);
    expect(ctrl.syncConfig.isSignedIn, isTrue);
    expect(ctrl.syncConfig.authPromptSeen, isTrue);
    expect(ctrl.syncConfig.cursor, 7);
    expect(ctrl.boards.any((b) => b.title == 'Облачная доска'), isTrue);

    force401 = true;
    await ctrl.syncNow();
    expect(ctrl.syncConfig.isSignedIn, isFalse);
    expect(ctrl.lastSyncError, contains('Сессия истекла'));
    ctrl.dispose();
  });
}

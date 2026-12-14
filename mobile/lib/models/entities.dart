class TimeSlotDef {
  const TimeSlotDef(this.index, this.start, this.end);

  final int index;
  final String start;
  final String end;

  String get displayRange => '$start – $end';

  int get startMinutes {
    final parts = start.split(':');
    return int.parse(parts[0]) * 60 + int.parse(parts[1]);
  }

  int get endMinutes {
    final parts = end.split(':');
    return int.parse(parts[0]) * 60 + int.parse(parts[1]);
  }
}

class ScheduleDefaults {
  static const List<TimeSlotDef> timeSlots = [
    TimeSlotDef(0, '08:30', '10:05'),
    TimeSlotDef(1, '10:25', '12:00'),
    TimeSlotDef(2, '12:40', '14:15'),
    TimeSlotDef(3, '14:35', '16:10'),
    TimeSlotDef(4, '16:30', '18:05'),
    TimeSlotDef(5, '18:25', '20:00'),
    TimeSlotDef(6, '20:20', '21:55'),
  ];

  static const List<String> dayShorts = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];

  static const List<String> dayFulls = [
    'Понедельник',
    'Вторник',
    'Среда',
    'Четверг',
    'Пятница',
    'Суббота',
    'Воскресенье',
  ];

  static const List<String> monthsGen = [
    'янв',
    'фев',
    'мар',
    'апр',
    'мая',
    'июн',
    'июл',
    'авг',
    'сен',
    'окт',
    'ноя',
    'дек',
  ];

  static const List<String> stickerNames = [
    'mint',
    'butter',
    'sky',
    'orchid',
    'coral',
    'lavender',
  ];

  static const Map<String, String> groupLabels = {
    'study': 'Учёба',
    'work': 'Работа',
    'life': 'Личное',
  };

  static const String defaultServerUrl = 'http://192.168.31.217:8443';
}

class BoardItem {
  const BoardItem({
    required this.syncId,
    required this.title,
    this.groupKind = 'study',
    this.sticker = 'mint',
    this.sortOrder = 0,
    required this.updatedAt,
    this.isDeleted = false,
  });

  final String syncId;
  final String title;
  final String groupKind;
  final String sticker;
  final int sortOrder;
  final String updatedAt;
  final bool isDeleted;

  BoardItem copyWith({
    String? title,
    String? groupKind,
    String? sticker,
    int? sortOrder,
    String? updatedAt,
    bool? isDeleted,
  }) =>
      BoardItem(
        syncId: syncId,
        title: title ?? this.title,
        groupKind: groupKind ?? this.groupKind,
        sticker: sticker ?? this.sticker,
        sortOrder: sortOrder ?? this.sortOrder,
        updatedAt: updatedAt ?? this.updatedAt,
        isDeleted: isDeleted ?? this.isDeleted,
      );

  Map<String, dynamic> toJson() => {
        'sync_id': syncId,
        'title': title,
        'group_kind': groupKind,
        'sticker': sticker,
        'sort_order': sortOrder,
        'updated_at': updatedAt,
        'is_deleted': isDeleted,
      };

  factory BoardItem.fromJson(Map<String, dynamic> json) => BoardItem(
        syncId: json['sync_id'] as String? ?? '',
        title: json['title'] as String? ?? '',
        groupKind: json['group_kind'] as String? ?? 'study',
        sticker: json['sticker'] as String? ?? 'mint',
        sortOrder: (json['sort_order'] as num?)?.toInt() ?? 0,
        updatedAt: json['updated_at'] as String? ?? '',
        isDeleted: json['is_deleted'] == true || json['is_deleted'] == 1,
      );
}

class BoardTaskItem {
  const BoardTaskItem({
    required this.syncId,
    required this.boardSyncId,
    required this.title,
    this.dueLabel = '',
    this.isUrgent = false,
    this.isDone = false,
    this.sortOrder = 0,
    required this.updatedAt,
    this.isDeleted = false,
  });

  final String syncId;
  final String boardSyncId;
  final String title;
  final String dueLabel;
  final bool isUrgent;
  final bool isDone;
  final int sortOrder;
  final String updatedAt;
  final bool isDeleted;

  BoardTaskItem copyWith({
    String? boardSyncId,
    String? title,
    String? dueLabel,
    bool? isUrgent,
    bool? isDone,
    int? sortOrder,
    String? updatedAt,
    bool? isDeleted,
  }) =>
      BoardTaskItem(
        syncId: syncId,
        boardSyncId: boardSyncId ?? this.boardSyncId,
        title: title ?? this.title,
        dueLabel: dueLabel ?? this.dueLabel,
        isUrgent: isUrgent ?? this.isUrgent,
        isDone: isDone ?? this.isDone,
        sortOrder: sortOrder ?? this.sortOrder,
        updatedAt: updatedAt ?? this.updatedAt,
        isDeleted: isDeleted ?? this.isDeleted,
      );

  Map<String, dynamic> toJson() => {
        'sync_id': syncId,
        'board_sync_id': boardSyncId,
        'title': title,
        'due_label': dueLabel,
        'is_urgent': isUrgent,
        'is_done': isDone,
        'sort_order': sortOrder,
        'updated_at': updatedAt,
        'is_deleted': isDeleted,
      };

  factory BoardTaskItem.fromJson(Map<String, dynamic> json) => BoardTaskItem(
        syncId: json['sync_id'] as String? ?? '',
        boardSyncId: json['board_sync_id'] as String? ?? '',
        title: json['title'] as String? ?? '',
        dueLabel: json['due_label'] as String? ?? '',
        isUrgent: json['is_urgent'] == true || json['is_urgent'] == 1,
        isDone: json['is_done'] == true || json['is_done'] == 1,
        sortOrder: (json['sort_order'] as num?)?.toInt() ?? 0,
        updatedAt: json['updated_at'] as String? ?? '',
        isDeleted: json['is_deleted'] == true || json['is_deleted'] == 1,
      );
}

class WeekFocusItem {
  const WeekFocusItem({
    required this.syncId,
    required this.weekStartIso,
    required this.title,
    this.isUrgent = false,
    this.isDone = false,
    this.sortOrder = 0,
    required this.updatedAt,
    this.isDeleted = false,
  });

  final String syncId;
  final String weekStartIso;
  final String title;
  final bool isUrgent;
  final bool isDone;
  final int sortOrder;
  final String updatedAt;
  final bool isDeleted;

  WeekFocusItem copyWith({
    String? weekStartIso,
    String? title,
    bool? isUrgent,
    bool? isDone,
    int? sortOrder,
    String? updatedAt,
    bool? isDeleted,
  }) =>
      WeekFocusItem(
        syncId: syncId,
        weekStartIso: weekStartIso ?? this.weekStartIso,
        title: title ?? this.title,
        isUrgent: isUrgent ?? this.isUrgent,
        isDone: isDone ?? this.isDone,
        sortOrder: sortOrder ?? this.sortOrder,
        updatedAt: updatedAt ?? this.updatedAt,
        isDeleted: isDeleted ?? this.isDeleted,
      );

  Map<String, dynamic> toJson() => {
        'sync_id': syncId,
        'week_start_iso': weekStartIso,
        'title': title,
        'is_urgent': isUrgent,
        'is_done': isDone,
        'sort_order': sortOrder,
        'updated_at': updatedAt,
        'is_deleted': isDeleted,
      };

  factory WeekFocusItem.fromJson(Map<String, dynamic> json) => WeekFocusItem(
        syncId: json['sync_id'] as String? ?? '',
        weekStartIso: json['week_start_iso'] as String? ?? '',
        title: json['title'] as String? ?? '',
        isUrgent: json['is_urgent'] == true || json['is_urgent'] == 1,
        isDone: json['is_done'] == true || json['is_done'] == 1,
        sortOrder: (json['sort_order'] as num?)?.toInt() ?? 0,
        updatedAt: json['updated_at'] as String? ?? '',
        isDeleted: json['is_deleted'] == true || json['is_deleted'] == 1,
      );
}

class SlotTaskItem {
  const SlotTaskItem({
    required this.syncId,
    required this.dateIso,
    required this.slotIndex,
    required this.title,
    this.sticker = 'butter',
    this.isUrgent = false,
    this.isDone = false,
    this.startMinutes,
    this.endMinutes,
    required this.updatedAt,
    this.isDeleted = false,
  });

  final String syncId;
  final String dateIso;
  final int slotIndex;
  final String title;
  final String sticker;
  final bool isUrgent;
  final bool isDone;
  final int? startMinutes;
  final int? endMinutes;
  final String updatedAt;
  final bool isDeleted;

  SlotTaskItem copyWith({
    String? dateIso,
    int? slotIndex,
    String? title,
    String? sticker,
    bool? isUrgent,
    bool? isDone,
    int? startMinutes,
    int? endMinutes,
    bool clearTimes = false,
    String? updatedAt,
    bool? isDeleted,
  }) =>
      SlotTaskItem(
        syncId: syncId,
        dateIso: dateIso ?? this.dateIso,
        slotIndex: slotIndex ?? this.slotIndex,
        title: title ?? this.title,
        sticker: sticker ?? this.sticker,
        isUrgent: isUrgent ?? this.isUrgent,
        isDone: isDone ?? this.isDone,
        startMinutes: clearTimes ? null : (startMinutes ?? this.startMinutes),
        endMinutes: clearTimes ? null : (endMinutes ?? this.endMinutes),
        updatedAt: updatedAt ?? this.updatedAt,
        isDeleted: isDeleted ?? this.isDeleted,
      );

  Map<String, dynamic> toJson() => {
        'sync_id': syncId,
        'date_iso': dateIso,
        'slot_index': slotIndex,
        'title': title,
        'sticker': sticker,
        'is_urgent': isUrgent,
        'is_done': isDone,
        'start_minutes': startMinutes,
        'end_minutes': endMinutes,
        'updated_at': updatedAt,
        'is_deleted': isDeleted,
      };

  factory SlotTaskItem.fromJson(Map<String, dynamic> json) => SlotTaskItem(
        syncId: json['sync_id'] as String? ?? '',
        dateIso: json['date_iso'] as String? ?? '',
        slotIndex: (json['slot_index'] as num?)?.toInt() ?? 0,
        title: json['title'] as String? ?? '',
        sticker: json['sticker'] as String? ?? 'butter',
        isUrgent: json['is_urgent'] == true || json['is_urgent'] == 1,
        isDone: json['is_done'] == true || json['is_done'] == 1,
        startMinutes: (json['start_minutes'] as num?)?.toInt(),
        endMinutes: (json['end_minutes'] as num?)?.toInt(),
        updatedAt: json['updated_at'] as String? ?? '',
        isDeleted: json['is_deleted'] == true || json['is_deleted'] == 1,
      );
}

class ClassScheduleItem {
  const ClassScheduleItem({
    required this.syncId,
    required this.dayOfWeek,
    required this.slotIndex,
    required this.title,
    this.room = '',
    this.sticker = 'mint',
    this.parityRule = 'all',
    this.shiftAnchorIso,
    this.shiftWorkDays = 2,
    this.shiftOffDays = 2,
    this.isEnabled = true,
    this.exactDateIso,
    this.source = 'manual',
    this.teacher = '',
    this.timeLabel = '',
    this.startMinutes,
    this.endMinutes,
    required this.updatedAt,
    this.isDeleted = false,
  });

  final String syncId;
  final int dayOfWeek;
  final int slotIndex;
  final String title;
  final String room;
  final String sticker;
  final String parityRule;
  final String? shiftAnchorIso;
  final int shiftWorkDays;
  final int shiftOffDays;
  final bool isEnabled;
  final String? exactDateIso;
  final String source;
  final String teacher;
  final String timeLabel;
  final int? startMinutes;
  final int? endMinutes;
  final String updatedAt;
  final bool isDeleted;

  ClassScheduleItem copyWith({
    int? dayOfWeek,
    int? slotIndex,
    String? title,
    String? room,
    String? sticker,
    String? parityRule,
    String? shiftAnchorIso,
    int? shiftWorkDays,
    int? shiftOffDays,
    bool? isEnabled,
    String? exactDateIso,
    bool clearExactDate = false,
    String? source,
    String? teacher,
    String? timeLabel,
    int? startMinutes,
    int? endMinutes,
    String? updatedAt,
    bool? isDeleted,
  }) =>
      ClassScheduleItem(
        syncId: syncId,
        dayOfWeek: dayOfWeek ?? this.dayOfWeek,
        slotIndex: slotIndex ?? this.slotIndex,
        title: title ?? this.title,
        room: room ?? this.room,
        sticker: sticker ?? this.sticker,
        parityRule: parityRule ?? this.parityRule,
        shiftAnchorIso: shiftAnchorIso ?? this.shiftAnchorIso,
        shiftWorkDays: shiftWorkDays ?? this.shiftWorkDays,
        shiftOffDays: shiftOffDays ?? this.shiftOffDays,
        isEnabled: isEnabled ?? this.isEnabled,
        exactDateIso: clearExactDate ? null : (exactDateIso ?? this.exactDateIso),
        source: source ?? this.source,
        teacher: teacher ?? this.teacher,
        timeLabel: timeLabel ?? this.timeLabel,
        startMinutes: startMinutes ?? this.startMinutes,
        endMinutes: endMinutes ?? this.endMinutes,
        updatedAt: updatedAt ?? this.updatedAt,
        isDeleted: isDeleted ?? this.isDeleted,
      );

  Map<String, dynamic> toJson() => {
        'sync_id': syncId,
        'day_of_week': dayOfWeek,
        'slot_index': slotIndex,
        'title': title,
        'room': room,
        'sticker': sticker,
        'parity_rule': parityRule,
        'shift_anchor_iso': shiftAnchorIso,
        'shift_work_days': shiftWorkDays,
        'shift_off_days': shiftOffDays,
        'is_enabled': isEnabled,
        'exact_date_iso': exactDateIso,
        'source': source,
        'teacher': teacher,
        'time_label': timeLabel,
        'start_minutes': startMinutes,
        'end_minutes': endMinutes,
        'updated_at': updatedAt,
        'is_deleted': isDeleted,
      };

  factory ClassScheduleItem.fromJson(Map<String, dynamic> json) => ClassScheduleItem(
        syncId: json['sync_id'] as String? ?? '',
        dayOfWeek: (json['day_of_week'] as num?)?.toInt() ?? 0,
        slotIndex: (json['slot_index'] as num?)?.toInt() ?? 0,
        title: json['title'] as String? ?? '',
        room: json['room'] as String? ?? '',
        sticker: json['sticker'] as String? ?? 'mint',
        parityRule: json['parity_rule'] as String? ?? 'all',
        shiftAnchorIso: json['shift_anchor_iso'] as String?,
        shiftWorkDays: (json['shift_work_days'] as num?)?.toInt() ?? 2,
        shiftOffDays: (json['shift_off_days'] as num?)?.toInt() ?? 2,
        isEnabled: json['is_enabled'] != false && json['is_enabled'] != 0,
        exactDateIso: json['exact_date_iso'] as String?,
        source: json['source'] as String? ?? 'manual',
        teacher: json['teacher'] as String? ?? '',
        timeLabel: json['time_label'] as String? ?? '',
        startMinutes: (json['start_minutes'] as num?)?.toInt(),
        endMinutes: (json['end_minutes'] as num?)?.toInt(),
        updatedAt: json['updated_at'] as String? ?? '',
        isDeleted: json['is_deleted'] == true || json['is_deleted'] == 1,
      );
}

class SyncChanges {
  const SyncChanges({
    this.boards = const [],
    this.boardTasks = const [],
    this.weekFocus = const [],
    this.slotTasks = const [],
    this.classSchedule = const [],
  });

  final List<BoardItem> boards;
  final List<BoardTaskItem> boardTasks;
  final List<WeekFocusItem> weekFocus;
  final List<SlotTaskItem> slotTasks;
  final List<ClassScheduleItem> classSchedule;

  bool get isEmpty =>
      boards.isEmpty &&
      boardTasks.isEmpty &&
      weekFocus.isEmpty &&
      slotTasks.isEmpty &&
      classSchedule.isEmpty;

  Map<String, dynamic> toJson() => {
        'boards': boards.map((e) => e.toJson()).toList(),
        'board_tasks': boardTasks.map((e) => e.toJson()).toList(),
        'week_focus': weekFocus.map((e) => e.toJson()).toList(),
        'slot_tasks': slotTasks.map((e) => e.toJson()).toList(),
        'class_schedule': classSchedule.map((e) => e.toJson()).toList(),
      };

  factory SyncChanges.fromJson(Map<String, dynamic> json) => SyncChanges(
        boards: (json['boards'] as List<dynamic>? ?? [])
            .map((e) => BoardItem.fromJson(e as Map<String, dynamic>))
            .toList(),
        boardTasks: (json['board_tasks'] as List<dynamic>? ?? [])
            .map((e) => BoardTaskItem.fromJson(e as Map<String, dynamic>))
            .toList(),
        weekFocus: (json['week_focus'] as List<dynamic>? ?? [])
            .map((e) => WeekFocusItem.fromJson(e as Map<String, dynamic>))
            .toList(),
        slotTasks: (json['slot_tasks'] as List<dynamic>? ?? [])
            .map((e) => SlotTaskItem.fromJson(e as Map<String, dynamic>))
            .toList(),
        classSchedule: (json['class_schedule'] as List<dynamic>? ?? [])
            .map((e) => ClassScheduleItem.fromJson(e as Map<String, dynamic>))
            .toList(),
      );
}

class SyncResponse {
  const SyncResponse({required this.newCursor, required this.changes});

  final int newCursor;
  final SyncChanges changes;

  factory SyncResponse.fromJson(Map<String, dynamic> json) => SyncResponse(
        newCursor: (json['new_cursor'] as num?)?.toInt() ?? 0,
        changes: SyncChanges.fromJson(
          json['changes'] as Map<String, dynamic>? ?? const {},
        ),
      );
}

class SyncConfig {
  const SyncConfig({
    this.serverUrl = ScheduleDefaults.defaultServerUrl,
    this.username = '',
    this.token = '',
    this.cursor = 0,
    this.lastSyncIso = '',
    this.authPromptSeen = false,
  });

  final String serverUrl;
  final String username;
  final String token;
  final int cursor;
  final String lastSyncIso;
  final bool authPromptSeen;

  bool get isSignedIn => token.trim().isNotEmpty;

  SyncConfig copyWith({
    String? serverUrl,
    String? username,
    String? token,
    int? cursor,
    String? lastSyncIso,
    bool? authPromptSeen,
  }) =>
      SyncConfig(
        serverUrl: serverUrl ?? this.serverUrl,
        username: username ?? this.username,
        token: token ?? this.token,
        cursor: cursor ?? this.cursor,
        lastSyncIso: lastSyncIso ?? this.lastSyncIso,
        authPromptSeen: authPromptSeen ?? this.authPromptSeen,
      );
}

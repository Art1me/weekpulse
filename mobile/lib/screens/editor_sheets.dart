import 'package:material_ui/material_ui.dart';

import '../models/entities.dart';
import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';

Future<void> showCreateItemSheet(
  BuildContext context,
  AppController controller, {
  int initialMode = 0, // 0=slot, 1=focus, 2=class, 3=board
  DateTime? defaultDate,
  String? defaultWeekStartIso,
}) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    backgroundColor: Colors.transparent,
    builder: (_) => _ItemEditorSheet(
      controller: controller,
      initialMode: initialMode,
      defaultDate: defaultDate ?? DateTime.now(),
      defaultWeekStartIso: defaultWeekStartIso ??
          RecurrenceService.toIsoDate(RecurrenceService.mondayOfWeek(DateTime.now())),
    ),
  );
}

Future<void> showEditSlotTaskSheet(
  BuildContext context,
  AppController controller,
  SlotTaskItem task,
) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    backgroundColor: Colors.transparent,
    builder: (_) => _ItemEditorSheet(
      controller: controller,
      initialMode: 0,
      defaultDate: RecurrenceService.parseIsoDate(task.dateIso),
      defaultWeekStartIso: RecurrenceService.toIsoDate(
        RecurrenceService.mondayOfWeek(RecurrenceService.parseIsoDate(task.dateIso)),
      ),
      editingSlotTask: task,
    ),
  );
}

Future<void> showEditClassSheet(
  BuildContext context,
  AppController controller,
  ClassScheduleItem item,
) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    backgroundColor: Colors.transparent,
    builder: (_) => _ItemEditorSheet(
      controller: controller,
      initialMode: 2,
      defaultDate: DateTime.now(),
      defaultWeekStartIso: RecurrenceService.toIsoDate(RecurrenceService.mondayOfWeek(DateTime.now())),
      editingClass: item,
    ),
  );
}

class _ItemEditorSheet extends StatefulWidget {
  const _ItemEditorSheet({
    required this.controller,
    required this.initialMode,
    required this.defaultDate,
    required this.defaultWeekStartIso,
    this.editingSlotTask,
    this.editingClass,
  });

  final AppController controller;
  final int initialMode;
  final DateTime defaultDate;
  final String defaultWeekStartIso;
  final SlotTaskItem? editingSlotTask;
  final ClassScheduleItem? editingClass;

  @override
  State<_ItemEditorSheet> createState() => _ItemEditorSheetState();
}

class _ItemEditorSheetState extends State<_ItemEditorSheet> {
  late int _mode;
  late TextEditingController _titleCtrl;
  late TextEditingController _roomCtrl;
  late TextEditingController _teacherCtrl;

  late DateTime _date;
  late int _startMin;
  late int _endMin;
  late String _sticker;
  late bool _isUrgent;
  late int _weekday;
  late String _parityRule;
  late String _boardGroup;

  bool get _isEditing => widget.editingSlotTask != null || widget.editingClass != null;

  @override
  void initState() {
    super.initState();
    _mode = widget.initialMode;
    _date = RecurrenceService.dateOnly(widget.defaultDate);

    if (widget.editingSlotTask != null) {
      final t = widget.editingSlotTask!;
      final (s, e) = RecurrenceService.getEffectiveRange(t.slotIndex, t.startMinutes, t.endMinutes);
      _titleCtrl = TextEditingController(text: t.title);
      _roomCtrl = TextEditingController();
      _teacherCtrl = TextEditingController();
      _startMin = s;
      _endMin = e;
      _sticker = t.sticker;
      _isUrgent = t.isUrgent;
      _weekday = RecurrenceService.monZeroWeekday(_date);
      _parityRule = 'all';
      _boardGroup = 'study';
    } else if (widget.editingClass != null) {
      final c = widget.editingClass!;
      final (s, e) = RecurrenceService.getEffectiveRange(
        c.slotIndex,
        c.startMinutes,
        c.endMinutes,
        timeLabel: c.timeLabel,
      );
      _titleCtrl = TextEditingController(text: c.title);
      _roomCtrl = TextEditingController(text: c.room);
      _teacherCtrl = TextEditingController(text: c.teacher);
      _startMin = s;
      _endMin = e;
      _sticker = c.sticker;
      _isUrgent = false;
      _weekday = c.dayOfWeek;
      _parityRule = c.parityRule;
      _boardGroup = 'study';
    } else {
      _titleCtrl = TextEditingController();
      _roomCtrl = TextEditingController();
      _teacherCtrl = TextEditingController();
      _startMin = ScheduleDefaults.timeSlots.first.startMinutes;
      _endMin = ScheduleDefaults.timeSlots.first.endMinutes;
      _sticker = _mode == 2 ? 'mint' : 'butter';
      _isUrgent = false;
      _weekday = RecurrenceService.monZeroWeekday(_date);
      _parityRule = 'all';
      _boardGroup = 'study';
    }
  }

  @override
  void dispose() {
    _titleCtrl.dispose();
    _roomCtrl.dispose();
    _teacherCtrl.dispose();
    super.dispose();
  }

  Future<void> _pickDate() async {
    final picked = await showDatePicker(
      context: context,
      initialDate: _date,
      firstDate: DateTime(2024),
      lastDate: DateTime(2032),
    );
    if (picked != null && mounted) {
      setState(() => _date = RecurrenceService.dateOnly(picked));
    }
  }

  Future<void> _pickTime({required bool isStart}) async {
    final initMins = isStart ? _startMin : _endMin;
    final picked = await showTimePicker(
      context: context,
      initialTime: TimeOfDay(hour: initMins ~/ 60, minute: initMins % 60),
      builder: (ctx, child) => MediaQuery(
        data: MediaQuery.of(ctx).copyWith(alwaysUse24HourFormat: true),
        child: child ?? const SizedBox.shrink(),
      ),
    );
    if (picked == null || !mounted) return;
    final mins = (picked.hour * 60 + picked.minute).clamp(0, 1439);
    setState(() {
      if (isStart) {
        _startMin = mins.clamp(0, 1438);
        if (_endMin <= _startMin) {
          _endMin = (_startMin + 60).clamp(1, 1439);
        }
      } else {
        _endMin = mins > _startMin ? mins : (_startMin + 30).clamp(1, 1439);
      }
    });
  }

  Future<void> _save() async {
    final title = _titleCtrl.text.trim();
    if (title.isEmpty) return;

    if (_mode == 0) {
      await widget.controller.saveSlotTask(
        existing: widget.editingSlotTask,
        dateIso: RecurrenceService.toIsoDate(_date),
        title: title,
        startMinutes: _startMin,
        endMinutes: _endMin,
        sticker: _sticker,
        isUrgent: _isUrgent,
      );
    } else if (_mode == 1) {
      await widget.controller.addWeekFocus(
        weekStartIso: widget.defaultWeekStartIso,
        title: title,
        isUrgent: _isUrgent,
      );
    } else if (_mode == 2) {
      await widget.controller.saveClassItem(
        existing: widget.editingClass,
        title: title,
        dayOfWeek: _weekday,
        parityRule: _parityRule,
        startMinutes: _startMin,
        endMinutes: _endMin,
        room: _roomCtrl.text,
        teacher: _teacherCtrl.text,
        sticker: _sticker,
      );
    } else if (_mode == 3) {
      await widget.controller.createBoard(
        title: title,
        groupKind: _boardGroup,
        sticker: _sticker,
      );
    }

    if (mounted) Navigator.of(context).pop();
  }

  Future<void> _delete() async {
    if (widget.editingSlotTask != null) {
      await widget.controller.deleteSlotTask(widget.editingSlotTask!);
    } else if (widget.editingClass != null) {
      await widget.controller.deleteClassItem(widget.editingClass!);
    }
    if (mounted) Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) {
    final pal = WeekPulsePalette.of(widget.controller.isDarkTheme);
    final bottomInset = MediaQuery.of(context).viewInsets.bottom;

    final sheetTitle = switch (_mode) {
      0 => widget.editingSlotTask != null ? 'Редактировать задачу' : 'Новая задача в день',
      1 => 'Задача в фокус недели',
      2 => widget.editingClass != null ? 'Редактировать пару' : 'Новое занятие / пара',
      _ => 'Новая доска',
    };

    return Container(
      padding: EdgeInsets.fromLTRB(16, 12, 16, 20 + bottomInset),
      decoration: BoxDecoration(
        color: pal.sheetBg,
        borderRadius: const BorderRadius.vertical(top: Radius.circular(26)),
        border: Border(top: BorderSide(color: pal.borderStrong)),
      ),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Center(
              child: Container(
                width: 42,
                height: 4,
                margin: const EdgeInsets.only(bottom: 12),
                decoration: BoxDecoration(
                  color: pal.textSubtle.withValues(alpha: 0.45),
                  borderRadius: BorderRadius.circular(999),
                ),
              ),
            ),
            Row(
              children: [
                Expanded(
                  child: Text(
                    sheetTitle,
                    style: TextStyle(color: pal.textPrimary, fontSize: 17, fontWeight: FontWeight.w700),
                  ),
                ),
                IconButton(
                  onPressed: () => Navigator.of(context).pop(),
                  icon: Icon(Icons.close_rounded, color: pal.textMuted),
                ),
              ],
            ),

            if (!_isEditing) ...[
              const SizedBox(height: 6),
              Wrap(
                spacing: 6,
                children: [
                  for (final entry in const [
                    (0, 'Задача'),
                    (1, 'Фокус'),
                    (2, 'Пара'),
                    (3, 'Доска'),
                  ])
                    ChoiceChip(
                      label: Text(entry.$2),
                      selected: _mode == entry.$1,
                      selectedColor: pal.accentSolid,
                      labelStyle: TextStyle(
                        color: _mode == entry.$1 ? Colors.white : pal.textPrimary,
                        fontWeight: FontWeight.w600,
                      ),
                      onSelected: (_) => setState(() {
                        _mode = entry.$1;
                        _sticker = _mode == 2 ? 'mint' : 'butter';
                      }),
                    ),
                ],
              ),
            ],
            const SizedBox(height: 12),

            TextField(
              controller: _titleCtrl,
              autofocus: true,
              decoration: InputDecoration(
                hintText: _mode == 3 ? 'Название доски (например: Курсовая)' : 'Название…',
              ),
            ),
            const SizedBox(height: 12),

            if (_mode == 0) ...[
              OutlinedButton.icon(
                onPressed: _pickDate,
                style: OutlinedButton.styleFrom(
                  minimumSize: const Size.fromHeight(44),
                  foregroundColor: pal.textPrimary,
                  side: BorderSide(color: pal.borderSoft),
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                ),
                icon: const Icon(Icons.calendar_today_rounded, size: 18),
                label: Text('Дата: ${RecurrenceService.formatPrettyDateRu(_date)}'),
              ),
              const SizedBox(height: 10),
            ],

            if (_mode == 2) ...[
              Row(
                children: [
                  Expanded(
                    child: DropdownButtonFormField<int>(
                      initialValue: _weekday,
                      dropdownColor: pal.sheetBg,
                      items: List.generate(
                        7,
                        (i) => DropdownMenuItem(value: i, child: Text(ScheduleDefaults.dayFulls[i])),
                      ),
                      onChanged: (v) {
                        if (v != null) setState(() => _weekday = v);
                      },
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: DropdownButtonFormField<String>(
                      initialValue: _parityRule,
                      dropdownColor: pal.sheetBg,
                      items: const [
                        DropdownMenuItem(value: 'all', child: Text('Все недели')),
                        DropdownMenuItem(value: 'even', child: Text('Чётные')),
                        DropdownMenuItem(value: 'odd', child: Text('Нечётные')),
                      ],
                      onChanged: (v) {
                        if (v != null) setState(() => _parityRule = v);
                      },
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _roomCtrl,
                      decoration: const InputDecoration(hintText: 'Аудитория'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: TextField(
                      controller: _teacherCtrl,
                      decoration: const InputDecoration(hintText: 'Преподаватель'),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
            ],

            if (_mode == 0 || _mode == 2) ...[
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton(
                      onPressed: () => _pickTime(isStart: true),
                      style: OutlinedButton.styleFrom(
                        minimumSize: const Size.fromHeight(44),
                        foregroundColor: pal.textPrimary,
                        side: BorderSide(color: pal.borderSoft),
                        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                      ),
                      child: Text('Начало: ${RecurrenceService.formatMinutes(_startMin)}'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: OutlinedButton(
                      onPressed: () => _pickTime(isStart: false),
                      style: OutlinedButton.styleFrom(
                        minimumSize: const Size.fromHeight(44),
                        foregroundColor: pal.textPrimary,
                        side: BorderSide(color: pal.borderSoft),
                        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                      ),
                      child: Text('Конец: ${RecurrenceService.formatMinutes(_endMin)}'),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              Wrap(
                spacing: 6,
                runSpacing: 4,
                children: [
                  for (final sl in ScheduleDefaults.timeSlots)
                    ActionChip(
                      label: Text(sl.start, style: TextStyle(color: pal.textPrimary, fontSize: 12)),
                      backgroundColor: pal.cardBg,
                      side: BorderSide(color: pal.borderSoft),
                      onPressed: () => setState(() {
                        _startMin = sl.startMinutes;
                        _endMin = sl.endMinutes;
                      }),
                    ),
                ],
              ),
              const SizedBox(height: 10),
            ],

            if (_mode == 3) ...[
              Wrap(
                spacing: 8,
                children: [
                  for (final entry in ScheduleDefaults.groupLabels.entries)
                    ChoiceChip(
                      label: Text(entry.value),
                      selected: _boardGroup == entry.key,
                      selectedColor: pal.accentSolid,
                      labelStyle: TextStyle(
                        color: _boardGroup == entry.key ? Colors.white : pal.textPrimary,
                        fontWeight: FontWeight.w600,
                      ),
                      onSelected: (_) => setState(() => _boardGroup = entry.key),
                    ),
                ],
              ),
              const SizedBox(height: 10),
            ],

            if (_mode == 0 || _mode == 2 || _mode == 3) ...[
              Text('Цвет карточки', style: TextStyle(color: pal.textMuted, fontSize: 12)),
              const SizedBox(height: 8),
              Row(
                children: [
                  for (final s in ScheduleDefaults.stickerNames) ...[
                    GestureDetector(
                      onTap: () => setState(() => _sticker = s),
                      child: Container(
                        width: 34,
                        height: 34,
                        margin: const EdgeInsets.only(right: 10),
                        decoration: BoxDecoration(
                          color: pal.sticker(s).bg,
                          borderRadius: BorderRadius.circular(11),
                          border: Border.all(
                            color: _sticker == s ? pal.textPrimary : pal.borderSoft,
                            width: _sticker == s ? 2.2 : 1,
                          ),
                        ),
                        child: _sticker == s
                            ? Icon(Icons.check_rounded, size: 18, color: pal.sticker(s).fg)
                            : null,
                      ),
                    ),
                  ],
                ],
              ),
              const SizedBox(height: 12),
            ],

            if (_mode == 0 || _mode == 1) ...[
              SwitchListTile(
                contentPadding: const EdgeInsets.symmetric(horizontal: 6),
                title: Text(
                  'Срочная задача ★',
                  style: TextStyle(color: pal.textPrimary, fontSize: 14, fontWeight: FontWeight.w600),
                ),
                value: _isUrgent,
                activeThumbColor: pal.accentSolid,
                onChanged: (v) => setState(() => _isUrgent = v),
              ),
              const SizedBox(height: 6),
            ],

            Row(
              children: [
                if (_isEditing) ...[
                  Expanded(
                    child: OutlinedButton(
                      onPressed: _delete,
                      style: OutlinedButton.styleFrom(
                        minimumSize: const Size.fromHeight(46),
                        foregroundColor: const Color(0xFFFB7185),
                        side: BorderSide(color: const Color(0xFFF43F5E).withValues(alpha: 0.45)),
                        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(15)),
                      ),
                      child: const Text('Удалить', style: TextStyle(fontWeight: FontWeight.w700)),
                    ),
                  ),
                  const SizedBox(width: 10),
                ],
                Expanded(
                  flex: 2,
                  child: PurpleGradientButton(
                    label: _isEditing ? 'Сохранить' : 'Добавить',
                    onPressed: _save,
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

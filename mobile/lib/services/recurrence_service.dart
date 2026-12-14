import 'dart:math';

import '../models/entities.dart';

class DayTimelineEvent {
  const DayTimelineEvent({
    required this.isClass,
    required this.startMin,
    required this.endMin,
    required this.sticker,
    this.classItem,
    this.slotTask,
  });

  final bool isClass;
  final int startMin;
  final int endMin;
  final String sticker;
  final ClassScheduleItem? classItem;
  final SlotTaskItem? slotTask;

  String get title => isClass ? classItem!.title : slotTask!.title;
  bool get isDone => !isClass && slotTask!.isDone;
  bool get isUrgent => !isClass && slotTask!.isUrgent;
}

class RecurrenceService {
  static int _lastUtcMicros = 0;

  static String nextUtcIso([String? previousIso]) {
    var micros = DateTime.now().toUtc().microsecondsSinceEpoch;
    if (previousIso != null && previousIso.trim().isNotEmpty) {
      final parsed = DateTime.tryParse(previousIso.trim());
      if (parsed != null) {
        final prevMicros = parsed.toUtc().microsecondsSinceEpoch;
        if (micros <= prevMicros) {
          micros = prevMicros + 1000;
        }
      }
    }
    if (micros <= _lastUtcMicros) {
      micros = _lastUtcMicros + 1000;
    }
    _lastUtcMicros = micros;
    return DateTime.fromMicrosecondsSinceEpoch(micros, isUtc: true).toIso8601String();
  }

  static int compareIsoUtc(String a, String b) {
    final da = DateTime.tryParse(a.trim());
    final db = DateTime.tryParse(b.trim());
    if (da != null && db != null) {
      return da.toUtc().compareTo(db.toUtc());
    }
    return a.compareTo(b);
  }

  static int monZeroWeekday(DateTime date) => (date.weekday - 1) % 7;

  static DateTime dateOnly(DateTime d) => DateTime(d.year, d.month, d.day);

  static String toIsoDate(DateTime date) {
    final y = date.year.toString().padLeft(4, '0');
    final m = date.month.toString().padLeft(2, '0');
    final d = date.day.toString().padLeft(2, '0');
    return '$y-$m-$d';
  }

  static DateTime parseIsoDate(String iso) {
    final parts = iso.split('-');
    if (parts.length != 3) return dateOnly(DateTime.now());
    return DateTime(
      int.tryParse(parts[0]) ?? DateTime.now().year,
      int.tryParse(parts[1]) ?? 1,
      int.tryParse(parts[2]) ?? 1,
    );
  }

  static DateTime mondayOfWeek(DateTime date) {
    final d = dateOnly(date);
    return d.subtract(Duration(days: monZeroWeekday(d)));
  }

  static DateTime shiftDate(DateTime date, int days) {
    final d = dateOnly(date);
    return DateTime(d.year, d.month, d.day + days);
  }

  static int _dayNumberUtc(DateTime d) =>
      DateTime.utc(d.year, d.month, d.day).difference(DateTime.utc(1970, 1, 1)).inDays;

  static String getWeekParity(DateTime date, DateTime anchorMonday, bool anchorIsEven) {
    final targetMon = mondayOfWeek(date);
    final normAnchor = mondayOfWeek(anchorMonday);
    final deltaDays = _dayNumberUtc(targetMon) - _dayNumberUtc(normAnchor);
    final deltaWeeks = deltaDays ~/ 7;
    final isEven = deltaWeeks.abs() % 2 == 0 ? anchorIsEven : !anchorIsEven;
    return isEven ? 'even' : 'odd';
  }

  static bool classAppliesToDate(ClassScheduleItem item, DateTime date, String parity) {
    if (!item.isEnabled || item.isDeleted) return false;

    final targetIso = toIsoDate(date);
    if (item.exactDateIso != null && item.exactDateIso!.trim().isNotEmpty) {
      return item.exactDateIso!.trim() == targetIso;
    }

    if (item.shiftAnchorIso != null && item.shiftAnchorIso!.trim().isNotEmpty) {
      final anchor = parseIsoDate(item.shiftAnchorIso!.trim());
      final work = max(1, item.shiftWorkDays);
      final off = max(1, item.shiftOffDays);
      final cycle = work + off;
      final delta = _dayNumberUtc(date) - _dayNumberUtc(anchor);
      final pos = ((delta % cycle) + cycle) % cycle;
      return pos < work;
    }

    if (item.dayOfWeek != monZeroWeekday(date)) return false;
    return item.parityRule == 'all' || item.parityRule.toLowerCase() == parity.toLowerCase();
  }

  static (int startMin, int endMin) getEffectiveRange(
    int slotIndex,
    int? startMinutes,
    int? endMinutes, {
    String timeLabel = '',
  }) {
    if (startMinutes != null && endMinutes != null && endMinutes > startMinutes) {
      return (startMinutes.clamp(0, 1438), endMinutes.clamp(1, 1439));
    }
    if (startMinutes != null) {
      final s = startMinutes.clamp(0, 1438);
      return (s, min(1439, s + 60));
    }
    final match = RegExp(r'^(\d{2}):(\d{2})\s*[–\-—]\s*(\d{2}):(\d{2})$').firstMatch(timeLabel.trim());
    if (match != null) {
      final s = int.parse(match.group(1)!) * 60 + int.parse(match.group(2)!);
      final e = int.parse(match.group(3)!) * 60 + int.parse(match.group(4)!);
      if (e > s) return (s, e);
    }
    final def = ScheduleDefaults.timeSlots[slotIndex.clamp(0, ScheduleDefaults.timeSlots.length - 1)];
    return (def.startMinutes, def.endMinutes);
  }

  static int mapMinutesToSlot(int startMinutes) {
    final clamped = startMinutes.clamp(0, 1439);
    for (var i = 0; i < ScheduleDefaults.timeSlots.length - 1; i++) {
      if (clamped < ScheduleDefaults.timeSlots[i].endMinutes) {
        return i;
      }
    }
    return ScheduleDefaults.timeSlots.length - 1;
  }

  static String formatMinutes(int totalMinutes) {
    final c = totalMinutes.clamp(0, 1439);
    final hh = (c ~/ 60).toString().padLeft(2, '0');
    final mm = (c % 60).toString().padLeft(2, '0');
    return '$hh:$mm';
  }

  static String formatTimeRange(int startMinutes, int endMinutes) =>
      '${formatMinutes(startMinutes)}–${formatMinutes(endMinutes)}';

  static String formatShortDate(DateTime d) =>
      '${d.day.toString().padLeft(2, '0')}.${d.month.toString().padLeft(2, '0')}';

  static String formatPrettyDateRu(DateTime d) {
    final dayName = ScheduleDefaults.dayFulls[monZeroWeekday(d)];
    final monthName = ScheduleDefaults.monthsGen[d.month - 1];
    return '$dayName, ${d.day} $monthName';
  }

  static List<DayTimelineEvent> buildDayTimeline({
    required DateTime date,
    required String parity,
    required Iterable<ClassScheduleItem> classes,
    required Iterable<SlotTaskItem> slotTasks,
  }) {
    final dateIso = toIsoDate(date);
    final events = <DayTimelineEvent>[];

    for (final c in classes) {
      if (!classAppliesToDate(c, date, parity)) continue;
      final (s, e) = getEffectiveRange(
        c.slotIndex,
        c.startMinutes,
        c.endMinutes,
        timeLabel: c.timeLabel,
      );
      events.add(
        DayTimelineEvent(
          isClass: true,
          startMin: s,
          endMin: e,
          sticker: c.sticker,
          classItem: c,
        ),
      );
    }

    for (final t in slotTasks) {
      if (t.isDeleted || t.dateIso != dateIso) continue;
      final (s, e) = getEffectiveRange(t.slotIndex, t.startMinutes, t.endMinutes);
      events.add(
        DayTimelineEvent(
          isClass: false,
          startMin: s,
          endMin: e,
          sticker: t.sticker,
          slotTask: t,
        ),
      );
    }

    events.sort((a, b) {
      final cmp = a.startMin.compareTo(b.startMin);
      return cmp != 0 ? cmp : a.endMin.compareTo(b.endMin);
    });
    return events;
  }
}

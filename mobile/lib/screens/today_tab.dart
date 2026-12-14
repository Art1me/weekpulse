import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'shared_widgets.dart';

class TodayTab extends StatefulWidget {
  const TodayTab({super.key, required this.controller});

  final AppController controller;

  @override
  State<TodayTab> createState() => _TodayTabState();
}

class _TodayTabState extends State<TodayTab> {
  Timer? _clockTimer;

  @override
  void initState() {
    super.initState();
    _clockTimer = Timer.periodic(const Duration(seconds: 20), (_) {
      if (mounted) setState(() {});
    });
  }

  @override
  void dispose() {
    _clockTimer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    final pal = WeekPulsePalette.of(ctrl.isDarkTheme);
    final now = DateTime.now();
    final today = RecurrenceService.dateOnly(now);
    final parity = ctrl.getWeekParity(today);
    final events = RecurrenceService.buildDayTimeline(
      date: today,
      parity: parity,
      classes: ctrl.classSchedule,
      slotTasks: ctrl.slotTasks,
    );

    final clockText =
        '${now.hour.toString().padLeft(2, '0')}:${now.minute.toString().padLeft(2, '0')}';
    final parityText = parity == 'even' ? 'Чётная неделя' : 'Нечётная неделя';
    final curWeekIso = RecurrenceService.toIsoDate(RecurrenceService.mondayOfWeek(today));

    return ListView(
      padding: const EdgeInsets.fromLTRB(14, 4, 14, 108),
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Сегодня',
                    style: TextStyle(
                      color: pal.textPrimary,
                      fontSize: 22,
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                  const SizedBox(height: 2),
                  Text(
                    '${RecurrenceService.formatPrettyDateRu(today)} · $parityText',
                    style: TextStyle(color: pal.textMuted, fontSize: 13),
                  ),
                ],
              ),
            ),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
              decoration: BoxDecoration(
                color: pal.elevatedCardBg,
                borderRadius: BorderRadius.circular(999),
                border: Border.all(color: pal.borderSoft),
              ),
              child: Text(
                clockText,
                style: TextStyle(color: pal.textPrimary, fontSize: 13, fontWeight: FontWeight.w700),
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),

        _HeroCard(
          palette: pal,
          nowMinutes: now.hour * 60 + now.minute,
          events: events,
        ),
        const SizedBox(height: 12),

        DayTimelineCard(
          palette: pal,
          controller: ctrl,
          title: 'Расписание на сегодня',
          addButtonLabel: 'Задача',
          date: today,
          events: events,
        ),
        const SizedBox(height: 12),

        WeekFocusCard(
          palette: pal,
          controller: ctrl,
          title: 'Фокус недели',
          weekStartIso: curWeekIso,
        ),
      ],
    );
  }
}

class _HeroCard extends StatelessWidget {
  const _HeroCard({
    required this.palette,
    required this.nowMinutes,
    required this.events,
  });

  final WeekPulsePalette palette;
  final int nowMinutes;
  final List<DayTimelineEvent> events;

  @override
  Widget build(BuildContext context) {
    DayTimelineEvent? active;
    for (final ev in events) {
      if (nowMinutes >= ev.startMin && nowMinutes < ev.endMin) {
        active = ev;
        break;
      }
    }

    DayTimelineEvent? next;
    if (active == null) {
      for (final ev in events) {
        if (ev.startMin > nowMinutes && !ev.isDone) {
          next = ev;
          break;
        }
      }
    }

    late String tagText;
    late String titleText;
    late String metaText;
    double? progress;

    if (active != null) {
      tagText = 'СЕЙЧАС · ${RecurrenceService.formatTimeRange(active.startMin, active.endMin)}';
      titleText = active.title;
      final left = (active.endMin - nowMinutes).clamp(0, 1440);
      final info = active.isClass
          ? [active.classItem!.room, active.classItem!.teacher].where((s) => s.isNotEmpty).join(' · ')
          : 'Слот-задача';
      metaText = '${info.isNotEmpty ? '$info · ' : ''}осталось $left мин';
      final span = (active.endMin - active.startMin).clamp(1, 1440);
      progress = ((nowMinutes - active.startMin) / span).clamp(0.0, 1.0);
    } else if (next != null) {
      tagText = 'ДАЛЕЕ · ${RecurrenceService.formatTimeRange(next.startMin, next.endMin)}';
      titleText = next.title;
      final until = (next.startMin - nowMinutes).clamp(1, 1440);
      final h = until ~/ 60;
      final m = until % 60;
      final wait = h > 0 ? 'через $h ч $m мин' : 'через $m мин';
      final info = next.isClass
          ? [next.classItem!.room, next.classItem!.teacher].where((s) => s.isNotEmpty).join(' · ')
          : 'Личная задача';
      metaText = info.isNotEmpty ? '$wait · $info' : wait;
    } else {
      tagText = 'ДЕНЬ ЗАВЕРШЁН';
      titleText = events.isNotEmpty ? 'На сегодня всё выполнено' : 'Свободный день';
      metaText = events.isNotEmpty
          ? 'Можно отдохнуть или спланировать завтра'
          : 'Нажмите + внизу, чтобы добавить задачу или пару';
    }

    return Container(
      padding: const EdgeInsets.all(15),
      decoration: BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [
            palette.accentSolid.withValues(alpha: 0.24),
            const Color(0xFFC09EFF).withValues(alpha: 0.14),
          ],
        ),
        borderRadius: BorderRadius.circular(20),
        border: Border.all(color: palette.accent.withValues(alpha: 0.36)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
            decoration: BoxDecoration(
              gradient: WeekPulsePalette.purpleGrad,
              borderRadius: BorderRadius.circular(999),
            ),
            child: Text(
              tagText,
              style: const TextStyle(color: Colors.white, fontSize: 11, fontWeight: FontWeight.w700),
            ),
          ),
          const SizedBox(height: 8),
          Text(
            titleText,
            style: TextStyle(color: palette.textPrimary, fontSize: 18, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 3),
          Text(metaText, style: TextStyle(color: palette.textMuted, fontSize: 13)),
          if (progress != null) ...[
            const SizedBox(height: 10),
            ClipRRect(
              borderRadius: BorderRadius.circular(999),
              child: LinearProgressIndicator(
                value: progress,
                minHeight: 7,
                backgroundColor: palette.cardBg,
                color: palette.accentSolid,
              ),
            ),
          ],
        ],
      ),
    );
  }
}

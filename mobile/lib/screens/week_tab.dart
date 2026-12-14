import 'package:material_ui/material_ui.dart';

import '../models/entities.dart';
import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'shared_widgets.dart';

class WeekTab extends StatefulWidget {
  const WeekTab({
    super.key,
    required this.controller,
    required this.selectedDate,
    required this.onSelectDate,
  });

  final AppController controller;
  final DateTime selectedDate;
  final ValueChanged<DateTime> onSelectDate;

  @override
  State<WeekTab> createState() => _WeekTabState();
}

class _WeekTabState extends State<WeekTab> {
  late DateTime _viewingMonday;

  @override
  void initState() {
    super.initState();
    _viewingMonday = RecurrenceService.mondayOfWeek(widget.selectedDate);
  }

  void _shiftWeek(int deltaWeeks) {
    final nextMon = RecurrenceService.shiftDate(_viewingMonday, deltaWeeks * 7);
    setState(() => _viewingMonday = nextMon);
    widget.onSelectDate(nextMon);
  }

  void _jumpToday() {
    final today = RecurrenceService.dateOnly(DateTime.now());
    setState(() => _viewingMonday = RecurrenceService.mondayOfWeek(today));
    widget.onSelectDate(today);
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    final pal = WeekPulsePalette.of(ctrl.isDarkTheme);
    final today = RecurrenceService.dateOnly(DateTime.now());
    final weekEnd = RecurrenceService.shiftDate(_viewingMonday, 6);
    final parity = ctrl.getWeekParity(_viewingMonday);
    final weekIso = RecurrenceService.toIsoDate(_viewingMonday);

    final selectedEvents = RecurrenceService.buildDayTimeline(
      date: widget.selectedDate,
      parity: ctrl.getWeekParity(widget.selectedDate),
      classes: ctrl.classSchedule,
      slotTasks: ctrl.slotTasks,
    );

    return ListView(
      padding: const EdgeInsets.fromLTRB(14, 4, 14, 108),
      children: [
        GlassCard(
          palette: pal,
          padding: const EdgeInsets.all(12),
          child: Column(
            children: [
              Row(
                children: [
                  _NavCircleBtn(icon: Icons.chevron_left_rounded, palette: pal, onTap: () => _shiftWeek(-1)),
                  const SizedBox(width: 6),
                  Expanded(
                    child: Column(
                      children: [
                        Text(
                          '${RecurrenceService.formatShortDate(_viewingMonday)} — ${RecurrenceService.formatShortDate(weekEnd)}',
                          style: TextStyle(color: pal.textPrimary, fontSize: 15, fontWeight: FontWeight.w700),
                        ),
                        Text(
                          parity == 'even' ? 'Чётная неделя' : 'Нечётная неделя',
                          style: TextStyle(color: pal.accent, fontSize: 12, fontWeight: FontWeight.w600),
                        ),
                      ],
                    ),
                  ),
                  TextButton(
                    onPressed: _jumpToday,
                    style: TextButton.styleFrom(
                      foregroundColor: pal.textPrimary,
                      backgroundColor: pal.cardBg,
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(999)),
                      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
                    ),
                    child: const Text('Сегодня', style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600)),
                  ),
                  const SizedBox(width: 6),
                  _NavCircleBtn(icon: Icons.chevron_right_rounded, palette: pal, onTap: () => _shiftWeek(1)),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                children: List.generate(7, (i) {
                  final d = RecurrenceService.shiftDate(_viewingMonday, i);
                  final isToday = d == today;
                  final isSelected = d == RecurrenceService.dateOnly(widget.selectedDate);
                  final count = RecurrenceService.buildDayTimeline(
                    date: d,
                    parity: parity,
                    classes: ctrl.classSchedule,
                    slotTasks: ctrl.slotTasks,
                  ).length;

                  return Expanded(
                    child: Padding(
                      padding: EdgeInsets.only(right: i < 6 ? 4 : 0),
                      child: GestureDetector(
                        onTap: () => widget.onSelectDate(d),
                        child: AnimatedContainer(
                          duration: const Duration(milliseconds: 140),
                          height: 62,
                          decoration: BoxDecoration(
                            gradient: isSelected ? WeekPulsePalette.purpleGrad : null,
                            color: isSelected ? null : pal.cardBg,
                            borderRadius: BorderRadius.circular(14),
                            border: Border.all(
                              color: isSelected
                                  ? Colors.transparent
                                  : (isToday ? pal.accentSolid : pal.borderSoft),
                              width: isToday ? 1.5 : 1,
                            ),
                          ),
                          child: Column(
                            mainAxisAlignment: MainAxisAlignment.center,
                            children: [
                              Text(
                                ScheduleDefaults.dayShorts[i],
                                style: TextStyle(
                                  color: isSelected ? Colors.white.withValues(alpha: 0.9) : pal.textMuted,
                                  fontSize: 11.5,
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                              const SizedBox(height: 2),
                              Text(
                                '${d.day}',
                                style: TextStyle(
                                  color: isSelected ? Colors.white : pal.textPrimary,
                                  fontSize: 15,
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                              const SizedBox(height: 3),
                              Container(
                                width: 5,
                                height: 5,
                                decoration: BoxDecoration(
                                  shape: BoxShape.circle,
                                  color: count == 0
                                      ? Colors.transparent
                                      : (isSelected ? Colors.white : pal.accent),
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  );
                }),
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),

        DayTimelineCard(
          palette: pal,
          controller: ctrl,
          title: RecurrenceService.formatPrettyDateRu(widget.selectedDate),
          addButtonLabel: 'В этот день',
          date: widget.selectedDate,
          events: selectedEvents,
        ),
        const SizedBox(height: 12),

        WeekFocusCard(
          palette: pal,
          controller: ctrl,
          title: 'Фокус этой недели',
          weekStartIso: weekIso,
          showProgressBar: false,
        ),
      ],
    );
  }
}

class _NavCircleBtn extends StatelessWidget {
  const _NavCircleBtn({
    required this.icon,
    required this.palette,
    required this.onTap,
  });

  final IconData icon;
  final WeekPulsePalette palette;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(12),
      child: Container(
        width: 36,
        height: 36,
        decoration: BoxDecoration(
          color: palette.cardBg,
          borderRadius: BorderRadius.circular(12),
          border: Border.all(color: palette.borderSoft),
        ),
        child: Icon(icon, color: palette.textPrimary, size: 22),
      ),
    );
  }
}

import 'package:material_ui/material_ui.dart';

import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'editor_sheets.dart';

class DayTimelineCard extends StatelessWidget {
  const DayTimelineCard({
    super.key,
    required this.palette,
    required this.controller,
    required this.title,
    required this.addButtonLabel,
    required this.date,
    required this.events,
  });

  final WeekPulsePalette palette;
  final AppController controller;
  final String title;
  final String addButtonLabel;
  final DateTime date;
  final List<DayTimelineEvent> events;

  @override
  Widget build(BuildContext context) {
    return GlassCard(
      palette: palette,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  title,
                  style: TextStyle(
                    color: palette.textPrimary,
                    fontSize: 15.5,
                    fontWeight: FontWeight.w700,
                  ),
                ),
              ),
              TextButton.icon(
                onPressed: () => showCreateItemSheet(
                  context,
                  controller,
                  initialMode: 0,
                  defaultDate: date,
                ),
                style: TextButton.styleFrom(
                  foregroundColor: palette.accent,
                  backgroundColor: palette.cardBg,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
                ),
                icon: const Icon(Icons.add_rounded, size: 17),
                label: Text(
                  addButtonLabel,
                  style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          if (events.isEmpty)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 8, horizontal: 2),
              child: Text(
                'Событий и задач на этот день пока нет.',
                style: TextStyle(color: palette.textMuted, fontSize: 13),
              ),
            )
          else
            for (var i = 0; i < events.length; i++) ...[
              if (i > 0) const SizedBox(height: 8),
              _EventTile(
                event: events[i],
                palette: palette,
                controller: controller,
              ),
            ],
        ],
      ),
    );
  }
}

class _EventTile extends StatelessWidget {
  const _EventTile({
    required this.event,
    required this.palette,
    required this.controller,
  });

  final DayTimelineEvent event;
  final WeekPulsePalette palette;
  final AppController controller;

  @override
  Widget build(BuildContext context) {
    final st = palette.sticker(event.sticker);
    final isDone = event.isDone;

    final subtitleParts = <String>[];
    if (event.isClass) {
      final c = event.classItem!;
      if (c.room.isNotEmpty) subtitleParts.add(c.room);
      if (c.teacher.isNotEmpty) subtitleParts.add(c.teacher);
      if (c.parityRule == 'even') subtitleParts.add('чётная');
      if (c.parityRule == 'odd') subtitleParts.add('нечётная');
    } else {
      subtitleParts.add('Задача');
    }

    return Opacity(
      opacity: isDone ? 0.60 : 1.0,
      child: Material(
        color: st.bg,
        borderRadius: BorderRadius.circular(15),
        child: InkWell(
          borderRadius: BorderRadius.circular(15),
          onTap: () {
            if (event.isClass) {
              showEditClassSheet(context, controller, event.classItem!);
            } else {
              showEditSlotTaskSheet(context, controller, event.slotTask!);
            }
          },
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 11),
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(15),
              border: Border.all(color: palette.borderSoft),
            ),
            child: Row(
              children: [
                SizedBox(
                  width: 50,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        RecurrenceService.formatMinutes(event.startMin),
                        style: TextStyle(
                          color: st.fg,
                          fontSize: 12.5,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                      Text(
                        RecurrenceService.formatMinutes(event.endMin),
                        style: TextStyle(
                          color: st.fg.withValues(alpha: 0.72),
                          fontSize: 11.5,
                          fontWeight: FontWeight.w500,
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        '${event.isUrgent ? '★ ' : ''}${event.title}',
                        style: TextStyle(
                          color: st.fg,
                          fontSize: 14.5,
                          fontWeight: FontWeight.w700,
                          decoration: isDone ? TextDecoration.lineThrough : null,
                        ),
                      ),
                      if (subtitleParts.isNotEmpty) ...[
                        const SizedBox(height: 2),
                        Text(
                          subtitleParts.join(' · '),
                          style: TextStyle(color: st.fg.withValues(alpha: 0.84), fontSize: 12),
                        ),
                      ],
                    ],
                  ),
                ),
                if (!event.isClass)
                  _CheckBoxPill(
                    checked: isDone,
                    borderColor: st.fg.withValues(alpha: 0.65),
                    onTap: () => controller.toggleSlotTaskDone(event.slotTask!),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class WeekFocusCard extends StatefulWidget {
  const WeekFocusCard({
    super.key,
    required this.palette,
    required this.controller,
    required this.title,
    required this.weekStartIso,
    this.showProgressBar = true,
  });

  final WeekPulsePalette palette;
  final AppController controller;
  final String title;
  final String weekStartIso;
  final bool showProgressBar;

  @override
  State<WeekFocusCard> createState() => _WeekFocusCardState();
}

class _WeekFocusCardState extends State<WeekFocusCard> {
  final _inputCtrl = TextEditingController();

  @override
  void dispose() {
    _inputCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitQuickAdd() async {
    final text = _inputCtrl.text.trim();
    if (text.isEmpty) return;
    _inputCtrl.clear();
    await widget.controller.addWeekFocus(weekStartIso: widget.weekStartIso, title: text);
  }

  @override
  Widget build(BuildContext context) {
    final pal = widget.palette;
    final items = widget.controller.weekFocus
        .where((x) => x.weekStartIso == widget.weekStartIso)
        .toList()
      ..sort((a, b) {
        final d = (a.isDone ? 1 : 0).compareTo(b.isDone ? 1 : 0);
        return d != 0 ? d : a.sortOrder.compareTo(b.sortOrder);
      });
    final doneCount = items.where((x) => x.isDone).length;
    final progress = items.isEmpty ? 0.0 : doneCount / items.length;

    return GlassCard(
      palette: pal,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  widget.title,
                  style: TextStyle(color: pal.textPrimary, fontSize: 15.5, fontWeight: FontWeight.w700),
                ),
              ),
              Text(
                '$doneCount/${items.length}',
                style: TextStyle(color: pal.textMuted, fontSize: 12.5, fontWeight: FontWeight.w600),
              ),
            ],
          ),
          if (widget.showProgressBar) ...[
            const SizedBox(height: 8),
            ClipRRect(
              borderRadius: BorderRadius.circular(999),
              child: LinearProgressIndicator(
                value: progress,
                minHeight: 7,
                backgroundColor: pal.cardBg,
                color: pal.accentSolid,
              ),
            ),
          ],
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: TextField(
                  controller: _inputCtrl,
                  textInputAction: TextInputAction.done,
                  onSubmitted: (_) => _submitQuickAdd(),
                  decoration: const InputDecoration(hintText: 'Быстрая цель на неделю…'),
                ),
              ),
              const SizedBox(width: 8),
              SizedBox(
                width: 44,
                height: 44,
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    gradient: WeekPulsePalette.purpleGrad,
                    borderRadius: BorderRadius.circular(14),
                  ),
                  child: IconButton(
                    onPressed: _submitQuickAdd,
                    icon: const Icon(Icons.add_rounded, color: Colors.white),
                  ),
                ),
              ),
            ],
          ),
          if (items.isEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 10, left: 2),
              child: Text(
                'Нет задач фокуса на эту неделю.',
                style: TextStyle(color: pal.textMuted, fontSize: 13),
              ),
            )
          else
            for (final it in items) ...[
              const SizedBox(height: 8),
              Opacity(
                opacity: it.isDone ? 0.60 : 1.0,
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                  decoration: BoxDecoration(
                    color: it.isUrgent ? pal.highlightBg : pal.elevatedCardBg,
                    borderRadius: BorderRadius.circular(14),
                    border: Border.all(color: pal.borderSoft),
                  ),
                  child: Row(
                    children: [
                      _CheckBoxPill(
                        checked: it.isDone,
                        borderColor: pal.accent,
                        onTap: () => widget.controller.toggleWeekFocusDone(it),
                      ),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          it.title,
                          style: TextStyle(
                            color: it.isUrgent ? pal.highlightFg : pal.textPrimary,
                            fontSize: 14,
                            fontWeight: FontWeight.w600,
                            decoration: it.isDone ? TextDecoration.lineThrough : null,
                          ),
                        ),
                      ),
                      IconButton(
                        visualDensity: VisualDensity.compact,
                        onPressed: () => widget.controller.toggleWeekFocusUrgent(it),
                        icon: Icon(
                          it.isUrgent ? Icons.star_rounded : Icons.star_border_rounded,
                          size: 20,
                          color: it.isUrgent
                              ? const Color(0xFFF59E0B)
                              : (it.isUrgent ? pal.highlightFg : pal.textMuted),
                        ),
                      ),
                      IconButton(
                        visualDensity: VisualDensity.compact,
                        onPressed: () => widget.controller.deleteWeekFocus(it),
                        icon: Icon(
                          Icons.close_rounded,
                          size: 18,
                          color: it.isUrgent ? pal.highlightFg : const Color(0xFFFB7185),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ],
        ],
      ),
    );
  }
}

class _CheckBoxPill extends StatelessWidget {
  const _CheckBoxPill({
    required this.checked,
    required this.borderColor,
    required this.onTap,
  });

  final bool checked;
  final Color borderColor;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return GestureDetector(
      onTap: onTap,
      behavior: HitTestBehavior.opaque,
      child: Padding(
        padding: const EdgeInsets.all(2),
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 140),
          width: 26,
          height: 26,
          decoration: BoxDecoration(
            gradient: checked ? WeekPulsePalette.purpleGrad : null,
            borderRadius: BorderRadius.circular(8),
            border: checked ? null : Border.all(color: borderColor, width: 1.6),
          ),
          child: checked ? const Icon(Icons.check_rounded, size: 17, color: Colors.white) : null,
        ),
      ),
    );
  }
}

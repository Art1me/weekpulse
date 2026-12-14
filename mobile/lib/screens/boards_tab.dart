import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../models/entities.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'editor_sheets.dart';

class BoardsTab extends StatefulWidget {
  const BoardsTab({super.key, required this.controller});

  final AppController controller;

  @override
  State<BoardsTab> createState() => _BoardsTabState();
}

class _BoardsTabState extends State<BoardsTab> {
  String _filter = 'all';
  String? _armedBoardDeleteId;
  Timer? _armTimer;
  final Map<String, TextEditingController> _taskInputs = {};

  TextEditingController _inputFor(String boardId) =>
      _taskInputs.putIfAbsent(boardId, TextEditingController.new);

  @override
  void dispose() {
    _armTimer?.cancel();
    for (final c in _taskInputs.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _submitBoardTask(String boardId) async {
    final ctrl = _inputFor(boardId);
    final title = ctrl.text.trim();
    if (title.isEmpty) return;
    ctrl.clear();
    await widget.controller.addBoardTask(boardSyncId: boardId, title: title);
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    final pal = WeekPulsePalette.of(ctrl.isDarkTheme);
    final boards = ctrl.boards
        .where((b) => _filter == 'all' || b.groupKind == _filter)
        .toList();

    final tasksByBoard = <String, List<BoardTaskItem>>{};
    for (final t in ctrl.boardTasks) {
      tasksByBoard.putIfAbsent(t.boardSyncId, () => []).add(t);
    }

    return ListView(
      padding: const EdgeInsets.fromLTRB(14, 4, 14, 108),
      children: [
        Row(
          children: [
            Expanded(
              child: SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: Row(
                  children: [
                    for (final entry in const [
                      ('all', 'Все'),
                      ('study', 'Учёба'),
                      ('work', 'Работа'),
                      ('life', 'Личное'),
                    ]) ...[
                      Padding(
                        padding: const EdgeInsets.only(right: 6),
                        child: ChoiceChip(
                          label: Text(entry.$2),
                          selected: _filter == entry.$1,
                          selectedColor: pal.accentSolid,
                          backgroundColor: pal.cardBg,
                          side: BorderSide(color: pal.borderSoft),
                          labelStyle: TextStyle(
                            color: _filter == entry.$1 ? Colors.white : pal.textPrimary,
                            fontWeight: FontWeight.w600,
                            fontSize: 13,
                          ),
                          onSelected: (_) => setState(() => _filter = entry.$1),
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
            const SizedBox(width: 6),
            InkWell(
              onTap: () => showCreateItemSheet(context, ctrl, initialMode: 3),
              borderRadius: BorderRadius.circular(14),
              child: Container(
                padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
                decoration: BoxDecoration(
                  gradient: WeekPulsePalette.purpleGrad,
                  borderRadius: BorderRadius.circular(14),
                ),
                child: const Text(
                  '+ Доска',
                  style: TextStyle(color: Colors.white, fontSize: 13, fontWeight: FontWeight.w700),
                ),
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),

        if (boards.isEmpty)
          GlassCard(
            palette: pal,
            child: Text(
              'Досок пока нет. Нажмите «+ Доска», чтобы создать первую.',
              style: TextStyle(color: pal.textMuted, fontSize: 13.5),
            ),
          )
        else
          for (final b in boards) ...[
            _buildBoardCard(context, pal, ctrl, b, tasksByBoard[b.syncId] ?? const []),
            const SizedBox(height: 12),
          ],
      ],
    );
  }

  Widget _buildBoardCard(
    BuildContext context,
    WeekPulsePalette pal,
    AppController ctrl,
    BoardItem board,
    List<BoardTaskItem> rawTasks,
  ) {
    final st = pal.sticker(board.sticker);
    final tasks = [...rawTasks]..sort((a, x) {
        final d = (a.isDone ? 1 : 0).compareTo(x.isDone ? 1 : 0);
        return d != 0 ? d : a.sortOrder.compareTo(x.sortOrder);
      });
    final openCount = tasks.where((t) => !t.isDone).length;
    final armed = _armedBoardDeleteId == board.syncId;
    final input = _inputFor(board.syncId);

    return ClipRRect(
      borderRadius: BorderRadius.circular(20),
      child: Container(
        decoration: BoxDecoration(
          color: pal.cardBg,
          borderRadius: BorderRadius.circular(20),
          border: Border.all(color: pal.borderSoft),
        ),
        child: Column(
          children: [
            Container(
              color: st.bg,
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 11),
              child: Row(
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          board.title,
                          style: TextStyle(color: st.fg, fontSize: 16, fontWeight: FontWeight.w700),
                        ),
                        Text(
                          '${ScheduleDefaults.groupLabels[board.groupKind] ?? board.groupKind} · активных: $openCount',
                          style: TextStyle(color: st.fg.withValues(alpha: 0.82), fontSize: 12, fontWeight: FontWeight.w600),
                        ),
                      ],
                    ),
                  ),
                  TextButton(
                    onPressed: () async {
                      if (!armed) {
                        _armTimer?.cancel();
                        setState(() => _armedBoardDeleteId = board.syncId);
                        _armTimer = Timer(const Duration(seconds: 3), () {
                          if (mounted && _armedBoardDeleteId == board.syncId) {
                            setState(() => _armedBoardDeleteId = null);
                          }
                        });
                        return;
                      }
                      _armTimer?.cancel();
                      setState(() => _armedBoardDeleteId = null);
                      await ctrl.deleteBoard(board);
                    },
                    style: TextButton.styleFrom(
                      foregroundColor: armed ? const Color(0xFFFB7185) : st.fg,
                      backgroundColor: armed ? Colors.red.withValues(alpha: 0.16) : Colors.black.withValues(alpha: 0.06),
                      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                      minimumSize: const Size(34, 32),
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(10)),
                    ),
                    child: Text(armed ? 'Удалить?' : '✕', style: const TextStyle(fontWeight: FontWeight.w700)),
                  ),
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.all(12),
              child: Column(
                children: [
                  Row(
                    children: [
                      Expanded(
                        child: TextField(
                          controller: input,
                          textInputAction: TextInputAction.done,
                          onSubmitted: (_) => _submitBoardTask(board.syncId),
                          decoration: const InputDecoration(hintText: 'Новая задача…'),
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
                            onPressed: () => _submitBoardTask(board.syncId),
                            icon: const Icon(Icons.add_rounded, color: Colors.white),
                          ),
                        ),
                      ),
                    ],
                  ),
                  for (final t in tasks) ...[
                    const SizedBox(height: 8),
                    Opacity(
                      opacity: t.isDone ? 0.60 : 1.0,
                      child: Container(
                        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                        decoration: BoxDecoration(
                          color: t.isUrgent ? pal.highlightBg : pal.elevatedCardBg,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(color: pal.borderSoft),
                        ),
                        child: Row(
                          children: [
                            GestureDetector(
                              onTap: () => ctrl.toggleBoardTaskDone(t),
                              child: Container(
                                width: 25,
                                height: 25,
                                decoration: BoxDecoration(
                                  gradient: t.isDone ? WeekPulsePalette.purpleGrad : null,
                                  borderRadius: BorderRadius.circular(8),
                                  border: t.isDone ? null : Border.all(color: pal.accent, width: 1.5),
                                ),
                                child: t.isDone
                                    ? const Icon(Icons.check_rounded, size: 16, color: Colors.white)
                                    : null,
                              ),
                            ),
                            const SizedBox(width: 9),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    t.title,
                                    style: TextStyle(
                                      color: t.isUrgent ? pal.highlightFg : pal.textPrimary,
                                      fontSize: 13.8,
                                      fontWeight: FontWeight.w600,
                                      decoration: t.isDone ? TextDecoration.lineThrough : null,
                                    ),
                                  ),
                                  if (t.dueLabel.isNotEmpty)
                                    Text(
                                      t.dueLabel,
                                      style: TextStyle(
                                        color: t.isUrgent ? pal.highlightFg.withValues(alpha: 0.78) : pal.textMuted,
                                        fontSize: 11.5,
                                      ),
                                    ),
                                ],
                              ),
                            ),
                            IconButton(
                              visualDensity: VisualDensity.compact,
                              onPressed: () => ctrl.toggleBoardTaskUrgent(t),
                              icon: Icon(
                                t.isUrgent ? Icons.star_rounded : Icons.star_border_rounded,
                                size: 19,
                                color: t.isUrgent ? const Color(0xFFF59E0B) : pal.textMuted,
                              ),
                            ),
                            InkWell(
                              onTap: () async {
                                await ctrl.sendBoardTaskToWeekFocus(t);
                                if (!context.mounted) return;
                                ScaffoldMessenger.of(context).showSnackBar(
                                  const SnackBar(
                                    content: Text('Отправлено в фокус текущей недели'),
                                    duration: Duration(seconds: 2),
                                  ),
                                );
                              },
                              borderRadius: BorderRadius.circular(9),
                              child: Container(
                                padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 5),
                                decoration: BoxDecoration(
                                  color: pal.accentSolid.withValues(alpha: 0.16),
                                  borderRadius: BorderRadius.circular(9),
                                ),
                                child: Text(
                                  '→нед',
                                  style: TextStyle(
                                    color: pal.accent,
                                    fontSize: 11.5,
                                    fontWeight: FontWeight.w700,
                                  ),
                                ),
                              ),
                            ),
                            IconButton(
                              visualDensity: VisualDensity.compact,
                              onPressed: () => ctrl.deleteBoardTask(t),
                              icon: const Icon(Icons.close_rounded, size: 18, color: Color(0xFFFB7185)),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

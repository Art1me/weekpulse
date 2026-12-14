import 'dart:ui';

import 'package:material_ui/material_ui.dart';

import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'boards_tab.dart';
import 'editor_sheets.dart';
import 'profile_tab.dart';
import 'today_tab.dart';
import 'week_tab.dart';

class HomeShell extends StatefulWidget {
  const HomeShell({super.key, required this.controller});

  final AppController controller;

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> with WidgetsBindingObserver {
  int _tab = 0; // 0=Today, 1=Week, 2=Boards, 3=Profile
  DateTime _selectedWeekDate = RecurrenceService.dateOnly(DateTime.now());

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed && widget.controller.syncConfig.isSignedIn) {
      widget.controller.syncNow();
    }
  }

  String _syncPillLabel(AppController ctrl) {
    if (!ctrl.syncConfig.isSignedIn) return 'Локально';
    if (ctrl.isSyncing) return '↻ Синхр…';
    if (ctrl.lastSyncError != null) {
      return ctrl.pendingCount > 0 ? '● Офлайн (${ctrl.pendingCount})' : '● Офлайн';
    }
    return ctrl.pendingCount > 0 ? '↻ v${ctrl.syncConfig.cursor} (${ctrl.pendingCount})' : '✓ v${ctrl.syncConfig.cursor}';
  }

  Color _syncPillColor(AppController ctrl, WeekPulsePalette pal) {
    if (!ctrl.syncConfig.isSignedIn) return pal.textMuted;
    if (ctrl.isSyncing) return pal.accent;
    if (ctrl.lastSyncError != null) return const Color(0xFFFB7185);
    return const Color(0xFF34D399);
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    final pal = WeekPulsePalette.of(ctrl.isDarkTheme);

    return Scaffold(
      body: GlassScaffoldBackground(
        palette: pal,
        child: SafeArea(
          bottom: false,
          child: Stack(
            children: [
              Column(
                children: [
                  // Top Bar
                  Padding(
                    padding: const EdgeInsets.fromLTRB(14, 8, 14, 8),
                    child: Row(
                      children: [
                        Container(
                          width: 36,
                          height: 36,
                          decoration: BoxDecoration(
                            gradient: WeekPulsePalette.purpleGrad,
                            borderRadius: BorderRadius.circular(11),
                          ),
                          child: const Center(
                            child: Icon(Icons.check_rounded, color: Colors.white, size: 22),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Text(
                          'WeekPulse',
                          style: TextStyle(
                            color: pal.textPrimary,
                            fontSize: 18,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        const Spacer(),
                        InkWell(
                          onTap: () {
                            if (ctrl.syncConfig.isSignedIn) {
                              ctrl.syncNow();
                            } else {
                              setState(() => _tab = 3);
                            }
                          },
                          borderRadius: BorderRadius.circular(999),
                          child: Container(
                            padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 7),
                            decoration: BoxDecoration(
                              color: pal.elevatedCardBg,
                              borderRadius: BorderRadius.circular(999),
                              border: Border.all(color: pal.borderSoft),
                            ),
                            child: Text(
                              _syncPillLabel(ctrl),
                              style: TextStyle(
                                color: _syncPillColor(ctrl, pal),
                                fontSize: 12,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                          ),
                        ),
                        const SizedBox(width: 6),
                        InkWell(
                          onTap: ctrl.toggleTheme,
                          borderRadius: BorderRadius.circular(12),
                          child: Container(
                            width: 38,
                            height: 38,
                            decoration: BoxDecoration(
                              color: pal.elevatedCardBg,
                              borderRadius: BorderRadius.circular(12),
                              border: Border.all(color: pal.borderSoft),
                            ),
                            child: Icon(
                              pal.isDark ? Icons.wb_sunny_outlined : Icons.nightlight_round,
                              color: pal.textPrimary,
                              size: 19,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),

                  // Active View
                  Expanded(
                    child: switch (_tab) {
                      0 => TodayTab(controller: ctrl),
                      1 => WeekTab(
                          controller: ctrl,
                          selectedDate: _selectedWeekDate,
                          onSelectDate: (d) => setState(() => _selectedWeekDate = d),
                        ),
                      2 => BoardsTab(controller: ctrl),
                      _ => ProfileTab(controller: ctrl),
                    },
                  ),
                ],
              ),

              // Floating Glass Bottom Dock
              Positioned(
                left: 12,
                right: 12,
                bottom: 12 + MediaQuery.of(context).padding.bottom,
                child: ClipRRect(
                  borderRadius: BorderRadius.circular(24),
                  child: BackdropFilter(
                    filter: ImageFilter.blur(sigmaX: 18, sigmaY: 18),
                    child: Container(
                      height: 64,
                      padding: const EdgeInsets.symmetric(horizontal: 6),
                      decoration: BoxDecoration(
                        color: pal.dockBg,
                        borderRadius: BorderRadius.circular(24),
                        border: Border.all(color: pal.borderSoft),
                      ),
                      child: Row(
                        children: [
                          Expanded(
                            child: _NavTabButton(
                              icon: Icons.wb_sunny_rounded,
                              label: 'Сегодня',
                              active: _tab == 0,
                              palette: pal,
                              onTap: () => setState(() => _tab = 0),
                            ),
                          ),
                          Expanded(
                            child: _NavTabButton(
                              icon: Icons.calendar_view_week_rounded,
                              label: 'Неделя',
                              active: _tab == 1,
                              palette: pal,
                              onTap: () => setState(() => _tab = 1),
                            ),
                          ),
                          GestureDetector(
                            onTap: () => showCreateItemSheet(
                              context,
                              ctrl,
                              initialMode: _tab == 2 ? 3 : 0,
                              defaultDate: _tab == 1 ? _selectedWeekDate : DateTime.now(),
                              defaultWeekStartIso: RecurrenceService.toIsoDate(
                                RecurrenceService.mondayOfWeek(
                                  _tab == 1 ? _selectedWeekDate : DateTime.now(),
                                ),
                              ),
                            ),
                            child: Container(
                              width: 50,
                              height: 50,
                              margin: const EdgeInsets.symmetric(horizontal: 4),
                              decoration: BoxDecoration(
                                gradient: WeekPulsePalette.purpleGrad,
                                borderRadius: BorderRadius.circular(18),
                                boxShadow: [
                                  BoxShadow(
                                    color: const Color(0xFF7C5CFA).withValues(alpha: 0.45),
                                    blurRadius: 14,
                                    offset: const Offset(0, 6),
                                  ),
                                ],
                              ),
                              child: const Icon(Icons.add_rounded, color: Colors.white, size: 28),
                            ),
                          ),
                          Expanded(
                            child: _NavTabButton(
                              icon: Icons.dashboard_rounded,
                              label: 'Доски',
                              active: _tab == 2,
                              palette: pal,
                              onTap: () => setState(() => _tab = 2),
                            ),
                          ),
                          Expanded(
                            child: _NavTabButton(
                              icon: Icons.tune_rounded,
                              label: 'Профиль',
                              active: _tab == 3,
                              palette: pal,
                              onTap: () => setState(() => _tab = 3),
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _NavTabButton extends StatelessWidget {
  const _NavTabButton({
    required this.icon,
    required this.label,
    required this.active,
    required this.palette,
    required this.onTap,
  });

  final IconData icon;
  final String label;
  final bool active;
  final WeekPulsePalette palette;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return GestureDetector(
      onTap: onTap,
      behavior: HitTestBehavior.opaque,
      child: Container(
        height: 50,
        margin: const EdgeInsets.symmetric(horizontal: 2),
        decoration: BoxDecoration(
          color: active ? palette.accentSolid.withValues(alpha: 0.16) : Colors.transparent,
          borderRadius: BorderRadius.circular(16),
        ),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Icon(icon, size: 20, color: active ? palette.accent : palette.textMuted),
            const SizedBox(height: 2),
            Text(
              label,
              style: TextStyle(
                color: active ? palette.accent : palette.textMuted,
                fontSize: 11,
                fontWeight: active ? FontWeight.w700 : FontWeight.w600,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

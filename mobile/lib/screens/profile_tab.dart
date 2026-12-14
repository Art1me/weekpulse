import 'package:material_ui/material_ui.dart';

import '../services/recurrence_service.dart';
import '../state/app_controller.dart';
import '../theme/glass_theme.dart';
import 'auth_screen.dart';

class ProfileTab extends StatefulWidget {
  const ProfileTab({super.key, required this.controller});

  final AppController controller;

  @override
  State<ProfileTab> createState() => _ProfileTabState();
}

class _ProfileTabState extends State<ProfileTab> {
  late final TextEditingController _serverCtrl;

  @override
  void initState() {
    super.initState();
    _serverCtrl = TextEditingController(text: widget.controller.syncConfig.serverUrl);
  }

  @override
  void dispose() {
    _serverCtrl.dispose();
    super.dispose();
  }

  Future<void> _saveServerUrl() async {
    try {
      await widget.controller.updateServerUrl(_serverCtrl.text);
      _serverCtrl.text = widget.controller.syncConfig.serverUrl;
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Адрес сервера сохранён')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(e.toString())),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    final pal = WeekPulsePalette.of(ctrl.isDarkTheme);
    final cfg = ctrl.syncConfig;
    final isEven = ctrl.getWeekParity(DateTime.now()) == 'even';

    if (_serverCtrl.text != cfg.serverUrl && !FocusScope.of(context).hasFocus) {
      _serverCtrl.text = cfg.serverUrl;
    }

    return ListView(
      padding: const EdgeInsets.fromLTRB(14, 4, 14, 108),
      children: [
        GlassCard(
          palette: pal,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Container(
                    width: 40,
                    height: 40,
                    decoration: BoxDecoration(
                      gradient: WeekPulsePalette.purpleGrad,
                      borderRadius: BorderRadius.circular(13),
                    ),
                    child: Icon(
                      cfg.isSignedIn ? Icons.cloud_done_rounded : Icons.person_outline_rounded,
                      color: Colors.white,
                      size: 22,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          cfg.isSignedIn ? '@${cfg.username}' : 'Локальный режим',
                          style: TextStyle(color: pal.textPrimary, fontSize: 16, fontWeight: FontWeight.w700),
                        ),
                        Text(
                          cfg.isSignedIn
                              ? 'Версия v${cfg.cursor}${ctrl.pendingCount > 0 ? ' · в очереди: ${ctrl.pendingCount}' : ''}'
                              : 'Аккаунт синхронизации не подключён',
                          style: TextStyle(color: pal.textMuted, fontSize: 12.5),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              if (ctrl.lastSyncError != null && ctrl.lastSyncError!.isNotEmpty) ...[
                const SizedBox(height: 8),
                Text(
                  'Ошибка: ${ctrl.lastSyncError}',
                  style: const TextStyle(color: Color(0xFFFB7185), fontSize: 12.5),
                ),
              ],
              const SizedBox(height: 12),
              Text('Сервер синхронизации', style: TextStyle(color: pal.textMuted, fontSize: 12)),
              const SizedBox(height: 5),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _serverCtrl,
                      keyboardType: TextInputType.url,
                      decoration: const InputDecoration(hintText: 'http://192.168.31.217:8443'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  OutlinedButton(
                    onPressed: _saveServerUrl,
                    style: OutlinedButton.styleFrom(
                      minimumSize: const Size(54, 46),
                      foregroundColor: pal.textPrimary,
                      side: BorderSide(color: pal.borderSoft),
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                    ),
                    child: const Text('Ок', style: TextStyle(fontWeight: FontWeight.w700)),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              if (cfg.isSignedIn)
                Row(
                  children: [
                    Expanded(
                      flex: 2,
                      child: PurpleGradientButton(
                        label: ctrl.isSyncing ? 'Синхронизация…' : 'Синхронизировать',
                        loading: ctrl.isSyncing,
                        height: 44,
                        onPressed: () => ctrl.syncNow(),
                      ),
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: OutlinedButton(
                        onPressed: ctrl.isSyncing ? null : ctrl.logout,
                        style: OutlinedButton.styleFrom(
                          minimumSize: const Size.fromHeight(44),
                          foregroundColor: const Color(0xFFFB7185),
                          side: BorderSide(color: const Color(0xFFF43F5E).withValues(alpha: 0.45)),
                          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                        ),
                        child: const Text('Выйти', style: TextStyle(fontWeight: FontWeight.w700)),
                      ),
                    ),
                  ],
                )
              else
                PurpleGradientButton(
                  label: 'Войти или создать аккаунт',
                  height: 44,
                  onPressed: () {
                    Navigator.of(context).push(
                      MaterialPageRoute<void>(
                        builder: (routeCtx) => AuthScreen(
                          controller: ctrl,
                          showSkipOffline: false,
                          onDone: () => Navigator.of(routeCtx).pop(),
                        ),
                      ),
                    );
                  },
                ),
            ],
          ),
        ),
        const SizedBox(height: 12),

        GlassCard(
          palette: pal,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'Тема оформления',
                style: TextStyle(color: pal.textPrimary, fontSize: 15.5, fontWeight: FontWeight.w700),
              ),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: _ThemeOptionButton(
                      label: 'Светлое стекло',
                      selected: !ctrl.isDarkTheme,
                      palette: pal,
                      onTap: () => ctrl.setThemeMode('light'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: _ThemeOptionButton(
                      label: 'Тёмное стекло',
                      selected: ctrl.isDarkTheme,
                      palette: pal,
                      onTap: () => ctrl.setThemeMode('dark'),
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),
        const SizedBox(height: 12),

        GlassCard(
          palette: pal,
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Чётность текущей недели',
                      style: TextStyle(color: pal.textPrimary, fontSize: 15, fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      'Сейчас: ${isEven ? 'Чётная неделя' : 'Нечётная неделя'} (${RecurrenceService.formatPrettyDateRu(DateTime.now())})',
                      style: TextStyle(color: pal.textMuted, fontSize: 12.5),
                    ),
                  ],
                ),
              ),
              OutlinedButton(
                onPressed: ctrl.flipCurrentWeekParity,
                style: OutlinedButton.styleFrom(
                  foregroundColor: pal.textPrimary,
                  side: BorderSide(color: pal.borderSoft),
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                ),
                child: const Text('Переключить ↻', style: TextStyle(fontWeight: FontWeight.w600)),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class _ThemeOptionButton extends StatelessWidget {
  const _ThemeOptionButton({
    required this.label,
    required this.selected,
    required this.palette,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final WeekPulsePalette palette;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return GestureDetector(
      onTap: onTap,
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 160),
        height: 44,
        decoration: BoxDecoration(
          gradient: selected ? WeekPulsePalette.purpleGrad : null,
          color: selected ? null : palette.cardBg,
          borderRadius: BorderRadius.circular(14),
          border: Border.all(color: selected ? Colors.transparent : palette.borderSoft),
        ),
        child: Center(
          child: Text(
            label,
            style: TextStyle(
              color: selected ? Colors.white : palette.textPrimary,
              fontSize: 13.5,
              fontWeight: FontWeight.w600,
            ),
          ),
        ),
      ),
    );
  }
}

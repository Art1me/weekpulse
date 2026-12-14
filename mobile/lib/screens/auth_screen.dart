import 'package:material_ui/material_ui.dart';

import '../state/app_controller.dart';
import '../theme/glass_theme.dart';

class AuthScreen extends StatefulWidget {
  const AuthScreen({
    super.key,
    required this.controller,
    this.showSkipOffline = true,
    this.onDone,
  });

  final AppController controller;
  final bool showSkipOffline;
  final VoidCallback? onDone;

  @override
  State<AuthScreen> createState() => _AuthScreenState();
}

class _AuthScreenState extends State<AuthScreen> {
  final _userCtrl = TextEditingController();
  final _passCtrl = TextEditingController();
  final _confirmCtrl = TextEditingController();
  late final TextEditingController _serverCtrl;

  bool _isRegister = false;
  bool _showServer = false;
  bool _obscurePass = true;
  bool _busy = false;
  String? _statusMsg;
  bool _isError = false;

  @override
  void initState() {
    super.initState();
    _serverCtrl = TextEditingController(text: widget.controller.syncConfig.serverUrl);
    if (widget.controller.syncConfig.username.isNotEmpty) {
      _userCtrl.text = widget.controller.syncConfig.username;
    }
  }

  @override
  void dispose() {
    _userCtrl.dispose();
    _passCtrl.dispose();
    _confirmCtrl.dispose();
    _serverCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_busy) return;
    final user = _userCtrl.text.trim();
    final pass = _passCtrl.text;
    final confirm = _confirmCtrl.text;
    final server = _serverCtrl.text.trim();

    if (user.length < 3) {
      setState(() {
        _isError = true;
        _statusMsg = 'Логин должен содержать минимум 3 символа.';
      });
      return;
    }
    if (pass.length < 4) {
      setState(() {
        _isError = true;
        _statusMsg = 'Пароль должен содержать минимум 4 символа.';
      });
      return;
    }
    if (_isRegister && pass != confirm) {
      setState(() {
        _isError = true;
        _statusMsg = 'Пароли не совпадают.';
      });
      return;
    }

    setState(() {
      _busy = true;
      _isError = false;
      _statusMsg = _isRegister ? 'Создаём аккаунт…' : 'Выполняем вход и синхронизацию…';
    });

    try {
      await widget.controller.authenticate(
        serverUrl: server,
        username: user,
        password: pass,
        isRegister: _isRegister,
      );
      if (!mounted) return;
      widget.onDone?.call();
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _isError = true;
        _statusMsg = e.toString();
      });
    } finally {
      if (mounted) {
        setState(() => _busy = false);
      }
    }
  }

  Future<void> _continueOffline() async {
    if (_busy) return;
    setState(() => _busy = true);
    await widget.controller.continueOffline(_serverCtrl.text);
    if (!mounted) return;
    setState(() => _busy = false);
    widget.onDone?.call();
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (context, _) {
        final pal = WeekPulsePalette.of(widget.controller.isDarkTheme);

        return Scaffold(
      body: GlassScaffoldBackground(
        palette: pal,
        child: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.symmetric(horizontal: 18, vertical: 16),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: GlassCard(
                  palette: pal,
                  elevated: true,
                  blur: true,
                  borderRadius: 26,
                  padding: const EdgeInsets.all(20),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Row(
                        children: [
                          Container(
                            width: 44,
                            height: 44,
                            decoration: BoxDecoration(
                              gradient: WeekPulsePalette.purpleGrad,
                              borderRadius: BorderRadius.circular(14),
                            ),
                            child: const Center(
                              child: Icon(Icons.check_rounded, color: Colors.white, size: 26),
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'Добро пожаловать в WeekPulse',
                                  style: TextStyle(
                                    color: pal.textPrimary,
                                    fontSize: 16.5,
                                    fontWeight: FontWeight.w700,
                                  ),
                                ),
                                const SizedBox(height: 2),
                                Text(
                                  'Синхронизация расписания и задач между ПК и телефоном',
                                  style: TextStyle(color: pal.textMuted, fontSize: 12),
                                ),
                              ],
                            ),
                          ),
                          IconButton(
                            onPressed: widget.controller.toggleTheme,
                            icon: Icon(
                              pal.isDark ? Icons.wb_sunny_outlined : Icons.nightlight_round,
                              color: pal.textMuted,
                            ),
                          ),
                          if (!widget.showSkipOffline && widget.onDone != null)
                            IconButton(
                              onPressed: _busy ? null : widget.onDone,
                              icon: Icon(Icons.close_rounded, color: pal.textMuted),
                            ),
                        ],
                      ),
                      const SizedBox(height: 16),

                      // Segmented login/register
                      Container(
                        padding: const EdgeInsets.all(4),
                        decoration: BoxDecoration(
                          color: pal.cardBg,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(color: pal.borderSoft),
                        ),
                        child: Row(
                          children: [
                            Expanded(
                              child: _SegmentButton(
                                label: 'Вход',
                                active: !_isRegister,
                                palette: pal,
                                onTap: _busy ? null : () => setState(() => _isRegister = false),
                              ),
                            ),
                            const SizedBox(width: 4),
                            Expanded(
                              child: _SegmentButton(
                                label: 'Регистрация',
                                active: _isRegister,
                                palette: pal,
                                onTap: _busy ? null : () => setState(() => _isRegister = true),
                              ),
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(height: 14),

                      Text('Логин', style: TextStyle(color: pal.textMuted, fontSize: 12)),
                      const SizedBox(height: 5),
                      TextField(
                        controller: _userCtrl,
                        enabled: !_busy,
                        textInputAction: TextInputAction.next,
                        decoration: const InputDecoration(hintText: 'Минимум 3 символа (a-z, 0-9, _.-)'),
                      ),
                      const SizedBox(height: 12),

                      Text('Пароль', style: TextStyle(color: pal.textMuted, fontSize: 12)),
                      const SizedBox(height: 5),
                      TextField(
                        controller: _passCtrl,
                        enabled: !_busy,
                        obscureText: _obscurePass,
                        textInputAction: _isRegister ? TextInputAction.next : TextInputAction.done,
                        onSubmitted: (_) {
                          if (!_isRegister) _submit();
                        },
                        decoration: InputDecoration(
                          hintText: 'Минимум 4 символа',
                          suffixIcon: IconButton(
                            onPressed: () => setState(() => _obscurePass = !_obscurePass),
                            icon: Icon(
                              _obscurePass ? Icons.visibility_outlined : Icons.visibility_off_outlined,
                              color: pal.textMuted,
                              size: 20,
                            ),
                          ),
                        ),
                      ),

                      if (_isRegister) ...[
                        const SizedBox(height: 12),
                        Text('Повторите пароль', style: TextStyle(color: pal.textMuted, fontSize: 12)),
                        const SizedBox(height: 5),
                        TextField(
                          controller: _confirmCtrl,
                          enabled: !_busy,
                          obscureText: _obscurePass,
                          textInputAction: TextInputAction.done,
                          onSubmitted: (_) => _submit(),
                          decoration: const InputDecoration(hintText: 'Введите пароль ещё раз'),
                        ),
                      ],
                      const SizedBox(height: 10),

                      Align(
                        alignment: Alignment.centerLeft,
                        child: TextButton.icon(
                          onPressed: _busy ? null : () => setState(() => _showServer = !_showServer),
                          style: TextButton.styleFrom(
                            padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
                            foregroundColor: pal.textMuted,
                          ),
                          icon: Icon(
                            _showServer ? Icons.expand_less_rounded : Icons.expand_more_rounded,
                            size: 18,
                          ),
                          label: Text(
                            'Сервер · ${_serverCtrl.text.trim().isEmpty ? 'не задан' : _serverCtrl.text.trim()}',
                            style: const TextStyle(fontSize: 12),
                          ),
                        ),
                      ),

                      if (_showServer) ...[
                        const SizedBox(height: 4),
                        TextField(
                          controller: _serverCtrl,
                          enabled: !_busy,
                          keyboardType: TextInputType.url,
                          onChanged: (_) => setState(() {}),
                          decoration: const InputDecoration(hintText: 'http://192.168.31.217:8443'),
                        ),
                        const SizedBox(height: 8),
                      ],

                      if (_statusMsg != null) ...[
                        const SizedBox(height: 4),
                        Text(
                          _statusMsg!,
                          style: TextStyle(
                            color: _isError ? const Color(0xFFFB7185) : pal.textMuted,
                            fontSize: 12.5,
                            fontWeight: FontWeight.w500,
                          ),
                        ),
                      ],
                      const SizedBox(height: 12),

                      PurpleGradientButton(
                        label: _isRegister ? 'Создать аккаунт' : 'Войти и синхронизировать',
                        loading: _busy,
                        onPressed: _submit,
                      ),

                      if (widget.showSkipOffline) ...[
                        const SizedBox(height: 10),
                        OutlinedButton(
                          onPressed: _busy ? null : _continueOffline,
                          style: OutlinedButton.styleFrom(
                            minimumSize: const Size.fromHeight(44),
                            foregroundColor: pal.textPrimary,
                            side: BorderSide(color: pal.borderSoft),
                            shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                          ),
                          child: const Text(
                            'Продолжить локально без аккаунта',
                            style: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w600),
                          ),
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'Аккаунт синхронизации можно подключить позже в Профиле',
                          textAlign: TextAlign.center,
                          style: TextStyle(color: pal.textSubtle, fontSize: 11.5),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
        );
      },
    );
  }
}

class _SegmentButton extends StatelessWidget {
  const _SegmentButton({
    required this.label,
    required this.active,
    required this.palette,
    required this.onTap,
  });

  final String label;
  final bool active;
  final WeekPulsePalette palette;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    return GestureDetector(
      onTap: onTap,
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 160),
        height: 36,
        decoration: BoxDecoration(
          gradient: active ? WeekPulsePalette.purpleGrad : null,
          borderRadius: BorderRadius.circular(10),
        ),
        child: Center(
          child: Text(
            label,
              style: TextStyle(
                color: active ? Colors.white : palette.textPrimary,
                fontSize: 13.5,
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
        ),
      );
  }
}

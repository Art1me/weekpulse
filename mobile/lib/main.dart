import 'package:material_ui/material_ui.dart';

import 'data/local_db.dart';
import 'screens/auth_screen.dart';
import 'screens/home_shell.dart';
import 'services/sync_service.dart';
import 'state/app_controller.dart';
import 'theme/glass_theme.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final controller = AppController(
    db: LocalDb(),
    syncService: SyncService(),
  );
  await controller.init();
  runApp(WeekPulseApp(controller: controller));
}

class WeekPulseApp extends StatelessWidget {
  const WeekPulseApp({super.key, required this.controller});

  final AppController controller;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final palette = WeekPulsePalette.of(controller.isDarkTheme);
        return MaterialApp(
          title: 'WeekPulse',
          debugShowCheckedModeBanner: false,
          theme: palette.toThemeData(),
          home: controller.shouldShowFirstLaunchAuth
              ? AuthScreen(controller: controller, showSkipOffline: true)
              : HomeShell(controller: controller),
        );
      },
    );
  }
}

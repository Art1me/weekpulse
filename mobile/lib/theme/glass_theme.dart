import 'dart:ui';

import 'package:material_ui/material_ui.dart';

class StickerColors {
  const StickerColors({required this.bg, required this.fg});
  final Color bg;
  final Color fg;
}

class WeekPulsePalette {
  const WeekPulsePalette({
    required this.isDark,
    required this.shellGradient,
    required this.orbPrimary,
    required this.orbSecondary,
    required this.cardBg,
    required this.elevatedCardBg,
    required this.dockBg,
    required this.sheetBg,
    required this.inputBg,
    required this.borderSoft,
    required this.borderStrong,
    required this.textPrimary,
    required this.textMuted,
    required this.textSubtle,
    required this.accent,
    required this.accentSolid,
    required this.highlightBg,
    required this.highlightFg,
    required this.stickers,
  });

  final bool isDark;
  final List<Color> shellGradient;
  final Color orbPrimary;
  final Color orbSecondary;
  final Color cardBg;
  final Color elevatedCardBg;
  final Color dockBg;
  final Color sheetBg;
  final Color inputBg;
  final Color borderSoft;
  final Color borderStrong;
  final Color textPrimary;
  final Color textMuted;
  final Color textSubtle;
  final Color accent;
  final Color accentSolid;
  final Color highlightBg;
  final Color highlightFg;
  final Map<String, StickerColors> stickers;

  StickerColors sticker(String name) =>
      stickers[name] ?? stickers['mint']!;

  static const LinearGradient purpleGrad = LinearGradient(
    begin: Alignment.topLeft,
    end: Alignment.bottomRight,
    colors: [Color(0xFFC09EFF), Color(0xFF7C5CFA)],
  );

  static const WeekPulsePalette dark = WeekPulsePalette(
    isDark: true,
    shellGradient: [Color(0xFF171426), Color(0xFF1E1933), Color(0xFF141729)],
    orbPrimary: Color(0x44C4B5FD),
    orbSecondary: Color(0x36F0ABFC),
    cardBg: Color(0x16FFFFFF),
    elevatedCardBg: Color(0x22FFFFFF),
    dockBg: Color(0xE018142A),
    sheetBg: Color(0xF619152B),
    inputBg: Color(0x1AFFFFFF),
    borderSoft: Color(0x24FFFFFF),
    borderStrong: Color(0x38FFFFFF),
    textPrimary: Color(0xFFF4F2FF),
    textMuted: Color(0xFFB1ABD0),
    textSubtle: Color(0xFF7E78A3),
    accent: Color(0xFFB794FF),
    accentSolid: Color(0xFF7C5CFA),
    highlightBg: Color(0x3DFACC15),
    highlightFg: Color(0xFFFEF08A),
    stickers: {
      'mint': StickerColors(bg: Color(0x366EE7B7), fg: Color(0xFFA7F3D0)),
      'butter': StickerColors(bg: Color(0x36FDE047), fg: Color(0xFFFEF08A)),
      'sky': StickerColors(bg: Color(0x367DD3FC), fg: Color(0xFFBAE6FD)),
      'orchid': StickerColors(bg: Color(0x36F0ABFC), fg: Color(0xFFF5D0FE)),
      'coral': StickerColors(bg: Color(0x36FDA4AF), fg: Color(0xFFFECDD3)),
      'lavender': StickerColors(bg: Color(0x3AC4B5FD), fg: Color(0xFFDDD6FE)),
    },
  );

  static const WeekPulsePalette light = WeekPulsePalette(
    isDark: false,
    shellGradient: [Color(0xFFF4EAFF), Color(0xFFFCEEF8), Color(0xFFE7EDFF)],
    orbPrimary: Color(0x7AB794FF),
    orbSecondary: Color(0x6AF9A8D4),
    cardBg: Color(0x96FFFFFF),
    elevatedCardBg: Color(0xD9FFFFFF),
    dockBg: Color(0xE6FFFFFF),
    sheetBg: Color(0xFAFBF8FF),
    inputBg: Color(0xDCFFFFFF),
    borderSoft: Color(0x286E6891),
    borderStrong: Color(0xEBFFFFFF),
    textPrimary: Color(0xFF231E41),
    textMuted: Color(0xFF6E6891),
    textSubtle: Color(0xFF9690B3),
    accent: Color(0xFF7C5CFA),
    accentSolid: Color(0xFF7C5CFA),
    highlightBg: Color(0xDDFEF08A),
    highlightFg: Color(0xFF3B2F0B),
    stickers: {
      'mint': StickerColors(bg: Color(0xFFD9F3DC), fg: Color(0xFF1D4D2B)),
      'butter': StickerColors(bg: Color(0xFFFEF0B3), fg: Color(0xFF5B4308)),
      'sky': StickerColors(bg: Color(0xFFD7ECFF), fg: Color(0xFF164470)),
      'orchid': StickerColors(bg: Color(0xFFF6D8FF), fg: Color(0xFF5E1D6E)),
      'coral': StickerColors(bg: Color(0xFFFFD9CC), fg: Color(0xFF6B2919)),
      'lavender': StickerColors(bg: Color(0xFFE2DBFF), fg: Color(0xFF3B2878)),
    },
  );

  static WeekPulsePalette of(bool isDark) => isDark ? dark : light;

  ThemeData toThemeData() {
    return ThemeData(
      brightness: isDark ? Brightness.dark : Brightness.light,
      useMaterial3: true,
      scaffoldBackgroundColor: Colors.transparent,
      colorScheme: ColorScheme.fromSeed(
        seedColor: accentSolid,
        brightness: isDark ? Brightness.dark : Brightness.light,
      ).copyWith(
        primary: accentSolid,
        surface: sheetBg,
        onSurface: textPrimary,
      ),
      textTheme: TextTheme(
        bodyLarge: TextStyle(color: textPrimary),
        bodyMedium: TextStyle(color: textPrimary),
        bodySmall: TextStyle(color: textMuted),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: inputBg,
        hintStyle: TextStyle(color: textSubtle, fontSize: 14),
        contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: BorderSide(color: borderSoft),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: BorderSide(color: borderSoft),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: BorderSide(color: accentSolid, width: 1.5),
        ),
      ),
    );
  }
}

class GlassScaffoldBackground extends StatelessWidget {
  const GlassScaffoldBackground({
    super.key,
    required this.palette,
    required this.child,
  });

  final WeekPulsePalette palette;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      decoration: BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: palette.shellGradient,
        ),
      ),
      child: Stack(
        children: [
          Positioned(
            top: -90,
            left: -70,
            child: IgnorePointer(
              child: Container(
                width: 280,
                height: 280,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  gradient: RadialGradient(
                    colors: [
                      palette.orbPrimary,
                      palette.orbPrimary.withValues(alpha: 0),
                    ],
                  ),
                ),
              ),
            ),
          ),
          Positioned(
            bottom: 40,
            right: -80,
            child: IgnorePointer(
              child: Container(
                width: 260,
                height: 260,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  gradient: RadialGradient(
                    colors: [
                      palette.orbSecondary,
                      palette.orbSecondary.withValues(alpha: 0),
                    ],
                  ),
                ),
              ),
            ),
          ),
          child,
        ],
      ),
    );
  }
}

class GlassCard extends StatelessWidget {
  const GlassCard({
    super.key,
    required this.palette,
    required this.child,
    this.padding = const EdgeInsets.all(14),
    this.borderRadius = 20,
    this.elevated = false,
    this.blur = false,
  });

  final WeekPulsePalette palette;
  final Widget child;
  final EdgeInsetsGeometry padding;
  final double borderRadius;
  final bool elevated;
  final bool blur;

  @override
  Widget build(BuildContext context) {
    final box = Container(
      padding: padding,
      decoration: BoxDecoration(
        color: elevated ? palette.elevatedCardBg : palette.cardBg,
        borderRadius: BorderRadius.circular(borderRadius),
        border: Border.all(color: palette.borderSoft),
      ),
      child: child,
    );
    if (!blur) return box;
    return ClipRRect(
      borderRadius: BorderRadius.circular(borderRadius),
      child: BackdropFilter(
        filter: ImageFilter.blur(sigmaX: 16, sigmaY: 16),
        child: box,
      ),
    );
  }
}

class PurpleGradientButton extends StatelessWidget {
  const PurpleGradientButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.loading = false,
    this.height = 46,
  });

  final String label;
  final VoidCallback? onPressed;
  final bool loading;
  final double height;

  @override
  Widget build(BuildContext context) {
    return SizedBox(
      height: height,
      width: double.infinity,
      child: DecoratedBox(
        decoration: BoxDecoration(
          gradient: onPressed == null ? null : WeekPulsePalette.purpleGrad,
          color: onPressed == null ? Colors.grey.withValues(alpha: 0.35) : null,
          borderRadius: BorderRadius.circular(15),
          boxShadow: onPressed == null
              ? null
              : [
                  BoxShadow(
                    color: const Color(0xFF7C5CFA).withValues(alpha: 0.30),
                    blurRadius: 16,
                    offset: const Offset(0, 6),
                  ),
                ],
        ),
        child: Material(
          color: Colors.transparent,
          child: InkWell(
            onTap: loading ? null : onPressed,
            borderRadius: BorderRadius.circular(15),
            child: Center(
              child: loading
                  ? const SizedBox(
                      width: 20,
                      height: 20,
                      child: CircularProgressIndicator(strokeWidth: 2.2, color: Colors.white),
                    )
                  : Text(
                      label,
                      style: const TextStyle(
                        color: Colors.white,
                        fontSize: 14.5,
                        fontWeight: FontWeight.w700,
                      ),
                    ),
            ),
          ),
        ),
      ),
    );
  }
}

import 'package:material_ui/material_ui.dart';

import 'maqtoop_ui.dart';

ThemeData maqtoopMobileTheme() => ThemeData(
  fontFamily: 'packages/maqtoop_ui/Maqtoob',
  fontFamilyFallback: const ['packages/maqtoop_ui/MaqtoobLatin'],
  scaffoldBackgroundColor: maqtoopCanvas,
  colorScheme: ColorScheme.fromSeed(seedColor: maqtoopRed).copyWith(
    primary: maqtoopRed,
    surface: Colors.white,
    onSurface: const Color(0xff171a20),
    outline: const Color(0xffdedfe6),
  ),
  cardTheme: CardThemeData(
    color: Colors.white,
    elevation: 0,
    shape: RoundedRectangleBorder(
      side: const BorderSide(color: Color(0xffe7e8ec)),
      borderRadius: BorderRadius.circular(14),
    ),
  ),
  navigationBarTheme: const NavigationBarThemeData(
    backgroundColor: Colors.white,
    indicatorColor: Color(0xffffe8ed),
  ),
  dialogTheme: DialogThemeData(
    backgroundColor: Colors.white,
    surfaceTintColor: Colors.transparent,
    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(15)),
  ),
  filledButtonTheme: FilledButtonThemeData(
    style: FilledButton.styleFrom(
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(9)),
    ),
  ),
);

/// Password sign-in for the current account API, using the mobile reference.
class MaqtoopMobileSignIn extends StatelessWidget {
  const MaqtoopMobileSignIn({
    super.key,
    required this.title,
    required this.heading,
    required this.description,
    required this.accountLabel,
    required this.submitLabel,
    required this.account,
    required this.password,
    required this.busy,
    required this.onSubmit,
    required this.onConfigureServer,
    this.showLogo = true,
    this.status,
  });

  final String title;
  final String heading;
  final String description;
  final String accountLabel;
  final String submitLabel;
  final TextEditingController account;
  final TextEditingController password;
  final bool busy;
  final VoidCallback onSubmit;
  final VoidCallback onConfigureServer;
  final bool showLogo;
  final String? status;

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      centerTitle: true,
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
      toolbarHeight: 46,
      title: Text(
        title,
        style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
      ),
      actions: [
        IconButton(
          tooltip: 'إعداد عنوان الخادم',
          onPressed: busy ? null : onConfigureServer,
          icon: const _SignInIcon('b771326021fb6333fe8c.png', size: 16),
        ),
      ],
    ),
    body: SafeArea(
      child: Column(
        children: [
          Expanded(
            child: SingleChildScrollView(
              padding: EdgeInsets.fromLTRB(11, showLogo ? 28 : 11, 11, 12),
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 440),
                  child: AutofillGroup(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        if (showLogo) ...[
                          Image.asset(
                            'assets/media/1a21aac70625752c7f8e.png',
                            package: 'maqtoop_ui',
                            height: 54.58,
                          ),
                          const SizedBox(height: 24),
                        ],
                        Container(
                          padding: const EdgeInsets.fromLTRB(11, 9, 11, 9),
                          decoration: BoxDecoration(
                            color: Colors.white,
                            border: Border.all(color: const Color(0xffe7e8ec)),
                            borderRadius: BorderRadius.circular(14),
                          ),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Text(
                                heading,
                                style: const TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.bold,
                                ),
                              ),
                              const SizedBox(height: 4),
                              Text(
                                description,
                                style: const TextStyle(
                                  color: Color(0xff626775),
                                  fontSize: 10,
                                ),
                              ),
                            ],
                          ),
                        ),
                        const SizedBox(height: 4),
                        _fieldLabel(accountLabel),
                        TextField(
                          controller: account,
                          enabled: !busy,
                          autofillHints: const [AutofillHints.username],
                          textDirection: TextDirection.ltr,
                          textInputAction: TextInputAction.next,
                          style: const TextStyle(fontSize: 11),
                          decoration: _field(
                            accountLabel,
                            showLogo
                                ? '7e7fbd62e836b5577a96.png'
                                : 'c2fba95f479cb092b420.png',
                          ),
                        ),
                        const SizedBox(height: 4),
                        _fieldLabel('كلمة المرور'),
                        TextField(
                          controller: password,
                          enabled: !busy,
                          obscureText: true,
                          autofillHints: const [AutofillHints.password],
                          textDirection: TextDirection.ltr,
                          onSubmitted: (_) {
                            if (!busy) onSubmit();
                          },
                          style: const TextStyle(fontSize: 11),
                          decoration: _field(
                            'كلمة المرور',
                            '72e5d2858739d65a5e67.png',
                          ),
                        ),
                        if (status case final message?) ...[
                          const SizedBox(height: 10),
                          Semantics(
                            liveRegion: true,
                            child: Text(
                              message,
                              style: const TextStyle(color: maqtoopRed),
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
          Container(
            width: double.infinity,
            color: Colors.white,
            padding: const EdgeInsets.fromLTRB(11, 9, 11, 9),
            child: Center(
              heightFactor: 1,
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: SizedBox(
                  width: double.infinity,
                  child: FilledButton(
                    style: FilledButton.styleFrom(
                      minimumSize: const Size.fromHeight(31),
                      visualDensity: VisualDensity.compact,
                      textStyle: const TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.w700,
                        fontFamily: 'packages/maqtoop_ui/Maqtoob',
                      ),
                    ),
                    onPressed: busy ? null : onSubmit,
                    child: Text(busy ? 'جارٍ تسجيل الدخول…' : submitLabel),
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    ),
  );

  Widget _fieldLabel(String label) => Padding(
    padding: const EdgeInsets.only(bottom: 2),
    child: ExcludeSemantics(
      child: Text(
        label,
        style: const TextStyle(
          fontSize: 10,
          fontWeight: FontWeight.w700,
          color: Color(0xff626775),
        ),
      ),
    ),
  );

  InputDecoration _field(String label, String asset) => InputDecoration(
    label: Semantics(label: label, child: const SizedBox.shrink()),
    isDense: true,
    contentPadding: const EdgeInsets.symmetric(horizontal: 9, vertical: 7),
    suffixIcon: Center(widthFactor: 1, child: _SignInIcon(asset)),
    suffixIconConstraints: const BoxConstraints(minWidth: 32, minHeight: 30),
    filled: true,
    fillColor: Colors.white,
    enabledBorder: OutlineInputBorder(
      borderSide: const BorderSide(color: Color(0xffdedfe6)),
      borderRadius: BorderRadius.circular(8),
    ),
    border: OutlineInputBorder(borderRadius: BorderRadius.circular(8)),
  );
}

class _SignInIcon extends StatelessWidget {
  const _SignInIcon(this.asset, {this.size = 14});

  final String asset;
  final double size;

  @override
  Widget build(BuildContext context) => Image.asset(
    'assets/media/$asset',
    package: 'maqtoop_ui',
    width: size,
    height: size,
  );
}

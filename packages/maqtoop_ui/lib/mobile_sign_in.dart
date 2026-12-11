import 'package:material_ui/material_ui.dart';

import 'maqtoop_ui.dart';

ThemeData maqtoopMobileTheme() => ThemeData(
  fontFamily: 'packages/maqtoop_ui/Maqtoob',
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
  final String? status;

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      centerTitle: true,
      backgroundColor: Colors.white,
      title: Text(title),
      actions: [
        IconButton(
          tooltip: 'إعداد عنوان الخادم',
          onPressed: busy ? null : onConfigureServer,
          icon: const Icon(Icons.settings_outlined),
        ),
      ],
    ),
    body: SafeArea(
      child: Column(
        children: [
          Expanded(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(16),
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 440),
                  child: AutofillGroup(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        const SizedBox(height: 12),
                        Image.asset(
                          'assets/media/1a21aac70625752c7f8e.png',
                          package: 'maqtoop_ui',
                          height: 56,
                        ),
                        const SizedBox(height: 24),
                        Container(
                          padding: const EdgeInsets.all(12),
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
                                  fontSize: 16,
                                  fontWeight: FontWeight.bold,
                                ),
                              ),
                              const SizedBox(height: 4),
                              Text(
                                description,
                                style: const TextStyle(
                                  color: Color(0xff626775),
                                ),
                              ),
                            ],
                          ),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: account,
                          enabled: !busy,
                          autofillHints: const [AutofillHints.username],
                          textDirection: TextDirection.ltr,
                          textInputAction: TextInputAction.next,
                          decoration: _field(accountLabel),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: password,
                          enabled: !busy,
                          obscureText: true,
                          autofillHints: const [AutofillHints.password],
                          textDirection: TextDirection.ltr,
                          onSubmitted: (_) {
                            if (!busy) onSubmit();
                          },
                          decoration: _field('كلمة المرور'),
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
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 10),
            child: Center(
              heightFactor: 1,
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: SizedBox(
                  width: double.infinity,
                  child: FilledButton(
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

  InputDecoration _field(String label) => InputDecoration(
    labelText: label,
    isDense: true,
    filled: true,
    fillColor: Colors.white,
    enabledBorder: OutlineInputBorder(
      borderSide: const BorderSide(color: Color(0xffdedfe6)),
      borderRadius: BorderRadius.circular(9),
    ),
    border: OutlineInputBorder(borderRadius: BorderRadius.circular(9)),
  );
}

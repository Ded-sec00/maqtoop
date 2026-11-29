import 'package:material_ui/material_ui.dart';

/// Visual login shell; session and permission decisions stay in AdminController.
class AdminLoginPanel extends StatelessWidget {
  const AdminLoginPanel({
    super.key,
    required this.formKey,
    required this.user,
    required this.password,
    required this.busy,
    required this.disabled,
    required this.obscure,
    required this.address,
    required this.onToggle,
    required this.onLogin,
    required this.onConfigure,
    this.error,
  });
  final GlobalKey<FormState> formKey;
  final TextEditingController user, password;
  final bool busy, disabled, obscure;
  final String address;
  final String? error;
  final VoidCallback onToggle, onLogin, onConfigure;

  Widget _intro(BuildContext context, bool wide) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Image.asset(
        'assets/maqtoop-logo-transparent.png',
        width: 190,
        height: 92,
        fit: BoxFit.contain,
        semanticLabel: 'مقطوب',
      ),
      const SizedBox(height: 24),
      const Text(
        'مراجعة مسودات الجوالات',
        style: TextStyle(
          fontSize: 28,
          height: 1.4,
          fontWeight: FontWeight.w700,
          color: Color(0xff171a20),
        ),
      ),
      const SizedBox(height: 10),
      const Text(
        'مساحة الإدارة لفحص ما يرسله التجار وتوثيق نتيجة المراجعة.',
        style: TextStyle(fontSize: 16, height: 1.7, color: Color(0xff5b6069)),
      ),
      if (wide) ...[
        const SizedBox(height: 28),
        for (final row in const [
          (Icons.photo_library_outlined, 'افحص البيانات والصور'),
          (Icons.compare_arrows, 'قارن تعديلات النسخ'),
          (Icons.rate_review_outlined, 'أرسل قرارًا واضحًا مع السبب'),
        ])
          Padding(
            padding: const EdgeInsets.only(bottom: 18),
            child: Row(
              children: [
                Icon(row.$1, size: 21, color: const Color(0xffab142a)),
                const SizedBox(width: 12),
                Expanded(
                  child: Text(row.$2, style: const TextStyle(fontSize: 15)),
                ),
              ],
            ),
          ),
      ],
      const SizedBox(height: 22),
      const Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(Icons.lock_outline, size: 18, color: Color(0xff6c717b)),
          SizedBox(width: 8),
          Expanded(
            child: Text(
              'مراجعة داخلية فقط؛ النشر والبيع متوقفان.',
              style: TextStyle(
                fontSize: 14,
                height: 1.6,
                color: Color(0xff5b6069),
              ),
            ),
          ),
        ],
      ),
    ],
  );

  Widget _form(BuildContext context) => Container(
    padding: const EdgeInsets.all(32),
    decoration: BoxDecoration(
      color: Colors.white,
      borderRadius: BorderRadius.circular(18),
      border: Border.all(color: const Color(0xffe4e6eb)),
    ),
    child: Form(
      key: formKey,
      child: FocusTraversalGroup(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const Text(
              'دخول الإدارة',
              style: TextStyle(fontSize: 24, fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 8),
            const Text(
              'استخدم حساب الإدارة المخصص لك.',
              style: TextStyle(color: Color(0xff5b6069), height: 1.6),
            ),
            const SizedBox(height: 28),
            const _FieldLabel('اسم الدخول'),
            const SizedBox(height: 8),
            TextFormField(
              key: const Key('login-name'),
              controller: user,
              enabled: !busy,
              textInputAction: TextInputAction.next,
              decoration: const InputDecoration(
                hintText: 'اسم حساب الإدارة',
                prefixIcon: Icon(Icons.person_outline),
              ),
              validator: (v) =>
                  v == null || v.trim().isEmpty ? 'أدخل اسم الدخول' : null,
            ),
            const SizedBox(height: 20),
            const _FieldLabel('كلمة المرور'),
            const SizedBox(height: 8),
            TextFormField(
              key: const Key('login-password'),
              controller: password,
              obscureText: obscure,
              enableSuggestions: false,
              autocorrect: false,
              enabled: !busy,
              textInputAction: TextInputAction.done,
              decoration: InputDecoration(
                hintText: 'أدخل كلمة المرور',
                prefixIcon: const Icon(Icons.lock_outline),
                suffixIcon: IconButton(
                  tooltip: obscure ? 'إظهار كلمة المرور' : 'إخفاء كلمة المرور',
                  onPressed: onToggle,
                  icon: Icon(
                    obscure
                        ? Icons.visibility_outlined
                        : Icons.visibility_off_outlined,
                  ),
                ),
              ),
              validator: (v) =>
                  v == null || v.isEmpty ? 'أدخل كلمة المرور' : null,
              onFieldSubmitted: (_) => onLogin(),
            ),
            if (error != null) ...[
              const SizedBox(height: 16),
              Semantics(
                liveRegion: true,
                child: Text(
                  error!,
                  style: const TextStyle(color: Color(0xffab142a), height: 1.6),
                ),
              ),
            ],
            const SizedBox(height: 28),
            FilledButton(
              key: const Key('login-submit'),
              onPressed: disabled || busy ? null : onLogin,
              child: Row(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  if (busy) ...[
                    const SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: Colors.white,
                      ),
                    ),
                    const SizedBox(width: 12),
                  ],
                  Text(busy ? 'جارٍ التحقق…' : 'دخول الإدارة'),
                  const SizedBox(width: 8),
                  if (!busy) const Icon(Icons.login, size: 18),
                ],
              ),
            ),
            const SizedBox(height: 22),
            const Divider(height: 1),
            const SizedBox(height: 14),
            TextButton.icon(
              onPressed: busy ? null : onConfigure,
              icon: const Icon(Icons.dns_outlined, size: 17),
              label: const Text('إعداد الاتصال'),
            ),
            Text(
              address,
              textDirection: TextDirection.ltr,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 12, color: Color(0xff6c717b)),
            ),
          ],
        ),
      ),
    ),
  );

  @override
  Widget build(BuildContext context) => Scaffold(
    body: Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(32),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 1040),
          child: LayoutBuilder(
            builder: (context, size) {
              if (size.maxWidth >= 860) {
                return Row(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  children: [
                    SizedBox(width: 430, child: _form(context)),
                    const SizedBox(width: 80),
                    Expanded(child: _intro(context, true)),
                  ],
                );
              }
              return Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 440),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      _intro(context, false),
                      const SizedBox(height: 28),
                      _form(context),
                    ],
                  ),
                ),
              );
            },
          ),
        ),
      ),
    ),
  );
}

class _FieldLabel extends StatelessWidget {
  const _FieldLabel(this.label);
  final String label;
  @override
  Widget build(BuildContext context) => Text(
    label,
    style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w600),
  );
}

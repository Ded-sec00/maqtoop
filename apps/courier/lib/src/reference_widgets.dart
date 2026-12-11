import 'package:material_ui/material_ui.dart';

const courierRed = Color(0xffe60022);
const courierInk = Color(0xff171a20);
const courierMuted = Color(0xff555a68);
const courierLine = Color(0xffe7e8ec);
const courierScrim = Color(0x5e171a22);

const referenceGreen = Color(0xff08794c);
const referenceBlue = Color(0xff2454aa);

Widget courierGlyph(String asset, {double size = 16, Color? color}) =>
    Image.asset(
      'assets/media/$asset.png',
      package: 'maqtoop_ui',
      width: size,
      height: size,
      color: color,
      excludeFromSemantics: true,
    );

BoxDecoration courierSurface({double radius = 10}) => BoxDecoration(
  color: Colors.white,
  border: Border.all(color: courierLine),
  borderRadius: BorderRadius.circular(radius),
);

class CourierReferenceRow extends StatelessWidget {
  const CourierReferenceRow({
    super.key,
    required this.title,
    required this.subtitle,
    required this.glyph,
    this.glyphColor,
    this.trailing,
    this.onTap,
  });

  final String title;
  final String subtitle;
  final String glyph;
  final Color? glyphColor;
  final Widget? trailing;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => Material(
    color: Colors.white,
    shape: RoundedRectangleBorder(
      borderRadius: BorderRadius.circular(10),
      side: const BorderSide(color: courierLine),
    ),
    child: InkWell(
      borderRadius: BorderRadius.circular(10),
      onTap: onTap,
      child: ConstrainedBox(
        constraints: const BoxConstraints(minHeight: 43),
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 5),
          child: Row(
            children: [
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 5),
                child: courierGlyph(glyph, color: glyphColor),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(
                      title,
                      style: const TextStyle(
                        color: courierInk,
                        fontSize: 11,
                        fontWeight: FontWeight.bold,
                        height: 1.4,
                      ),
                    ),
                    Text(
                      subtitle,
                      style: const TextStyle(
                        color: courierMuted,
                        fontSize: 9,
                        height: 1.4,
                      ),
                    ),
                  ],
                ),
              ),
              if (trailing != null) ...[const SizedBox(width: 5), trailing!],
            ],
          ),
        ),
      ),
    ),
  );
}

class CourierReferenceBadge extends StatelessWidget {
  const CourierReferenceBadge(
    this.text, {
    super.key,
    this.foreground = const Color(0xffb80e2b),
    this.background = const Color(0xfffff0f2),
    this.glyph = '7c4f475e11ff5fdd020b',
  });

  final String text;
  final Color foreground;
  final Color background;
  final String glyph;

  @override
  Widget build(BuildContext context) => DecoratedBox(
    decoration: BoxDecoration(
      color: background,
      borderRadius: BorderRadius.circular(99),
    ),
    child: Padding(
      padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          courierGlyph(glyph, size: 12, color: foreground),
          const SizedBox(width: 4),
          Text(
            text,
            style: TextStyle(
              color: foreground,
              fontSize: 9,
              fontWeight: FontWeight.bold,
              height: 1.4,
            ),
          ),
        ],
      ),
    ),
  );
}

class CourierReferenceNotice extends StatelessWidget {
  const CourierReferenceNotice(this.text, {super.key, this.warning = false});

  final String text;
  final bool warning;

  @override
  Widget build(BuildContext context) {
    final color = warning ? const Color(0xffa4520b) : referenceBlue;
    return DecoratedBox(
      decoration: BoxDecoration(
        color: warning ? const Color(0xfffff1dc) : const Color(0xffeaf0ff),
        borderRadius: BorderRadius.circular(9),
      ),
      child: Padding(
        padding: const EdgeInsets.all(9),
        child: Row(
          children: [
            courierGlyph(
              warning ? 'da5f207712e69b52a93a' : '4dd221214efeaff2bace',
              size: 14,
              color: color,
            ),
            const SizedBox(width: 7),
            Expanded(
              child: Text(
                text,
                style: TextStyle(color: color, fontSize: 10, height: 1.4),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class CourierReferenceAction extends StatelessWidget {
  const CourierReferenceAction(
    this.text, {
    super.key,
    required this.onPressed,
    this.glyph,
    this.primary = true,
  });

  final String text;
  final VoidCallback? onPressed;
  final String? glyph;
  final bool primary;

  @override
  Widget build(BuildContext context) {
    final label = Row(
      mainAxisAlignment: MainAxisAlignment.center,
      mainAxisSize: MainAxisSize.min,
      children: [
        if (glyph case final asset?) ...[
          courierGlyph(
            asset,
            size: 14,
            color: primary ? Colors.white : courierInk,
          ),
          const SizedBox(width: 5),
        ],
        Flexible(child: Text(text, textAlign: TextAlign.center)),
      ],
    );
    final shape = RoundedRectangleBorder(
      borderRadius: BorderRadius.circular(8),
    );
    const textStyle = TextStyle(fontSize: 11, fontWeight: FontWeight.bold);
    return primary
        ? FilledButton(
            onPressed: onPressed,
            style: FilledButton.styleFrom(
              backgroundColor: courierRed,
              foregroundColor: Colors.white,
              minimumSize: const Size(0, 32),
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              shape: shape,
              textStyle: textStyle,
              tapTargetSize: MaterialTapTargetSize.shrinkWrap,
            ),
            child: label,
          )
        : OutlinedButton(
            onPressed: onPressed,
            style: OutlinedButton.styleFrom(
              foregroundColor: courierInk,
              backgroundColor: Colors.white,
              side: const BorderSide(color: Color(0xffdcdee4)),
              minimumSize: const Size(0, 32),
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              shape: shape,
              textStyle: textStyle,
              tapTargetSize: MaterialTapTargetSize.shrinkWrap,
            ),
            child: label,
          );
  }
}

class CourierProofSheet extends StatefulWidget {
  const CourierProofSheet({
    super.key,
    required this.orderId,
    required this.isPickup,
    this.pendingProof,
  });

  final String orderId;
  final bool isPickup;
  final String? pendingProof;

  @override
  State<CourierProofSheet> createState() => _CourierProofSheetState();
}

class _CourierProofSheetState extends State<CourierProofSheet> {
  bool _enteringCode = false;
  String _code = '';

  @override
  Widget build(BuildContext context) {
    final capture =
        widget.isPickup || _enteringCode || widget.pendingProof != null;
    final title = widget.isPickup
        ? 'إثبات الاستلام'
        : capture
        ? 'إثبات التسليم'
        : 'كيف تثبت التسليم؟';
    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(context).bottom),
      child: SafeArea(
        top: false,
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(13, 13, 13, 14),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Align(
                child: Container(
                  width: 36,
                  height: 4,
                  decoration: BoxDecoration(
                    color: const Color(0xffd9dbe1),
                    borderRadius: BorderRadius.circular(4),
                  ),
                ),
              ),
              Row(
                children: [
                  Expanded(
                    child: Text(
                      title,
                      style: const TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                      ),
                    ),
                  ),
                  IconButton(
                    tooltip: 'إغلاق',
                    onPressed: () => Navigator.pop(context),
                    icon: courierGlyph('30cceb16cc4b6ee82086'),
                  ),
                ],
              ),
              if (!capture) ...[
                const CourierReferenceRow(
                  title: 'مسح باركود الطرد',
                  subtitle: 'الكاميرا غير مفعّلة لهذا الحساب',
                  glyph: 'fb28ac21d09ae9cf43cf',
                ),
                const SizedBox(height: 9),
                CourierReferenceRow(
                  title: 'رمز إثبات التسليم',
                  subtitle: 'أدخله بعد تسليم الطرد للعميل',
                  glyph: '0d0b44aed5f8289a1b44',
                  trailing: CourierReferenceAction(
                    'إدخال',
                    primary: false,
                    onPressed: () => setState(() => _enteringCode = true),
                  ),
                  onTap: () => setState(() => _enteringCode = true),
                ),
                const SizedBox(height: 9),
                const CourierReferenceRow(
                  title: 'إرفاق صورة',
                  subtitle: 'رفع صور الإثبات غير مفعّل لهذا الحساب',
                  glyph: 'fce429d7ff5369a042d5',
                ),
              ] else ...[
                CourierReferenceNotice(
                  widget.pendingProof != null
                      ? 'أعد المحاولة بنفس رمز الإثبات للطلب #${widget.orderId}.'
                      : widget.isPickup
                      ? 'أدخل الرمز بعد استلام الطرد للطلب #${widget.orderId}.'
                      : 'أدخل الرمز بعد تسليم الطرد للطلب #${widget.orderId}.',
                ),
                if (widget.pendingProof == null) ...[
                  const SizedBox(height: 9),
                  TextField(
                    onChanged: (value) => setState(() => _code = value.trim()),
                    obscureText: true,
                    textDirection: TextDirection.ltr,
                    decoration: InputDecoration(
                      labelText: widget.isPickup
                          ? 'رمز الاستلام من التاجر'
                          : 'رمز التسليم من العميل',
                      isDense: true,
                      border: OutlineInputBorder(
                        borderRadius: BorderRadius.circular(8),
                      ),
                    ),
                  ),
                ],
                const SizedBox(height: 9),
                CourierReferenceAction(
                  widget.pendingProof == null
                      ? 'تأكيد وإرسال'
                      : 'إعادة إرسال نفس الإثبات',
                  glyph: 'ad75597a7bfc5f8b7074',
                  onPressed: widget.pendingProof == null && _code.isEmpty
                      ? null
                      : () => Navigator.pop(
                          context,
                          widget.pendingProof ?? _code,
                        ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

part of 'app.dart';

// Native content coordinates from the 312×626 company reference. The screen
// shell supplies the Android status and navigation areas.
const _referenceInk = Color(0xff171a20);
const _referenceMuted = Color(0xff555a68);
const _referenceBorder = Color(0xffe7e8ec);
const _referenceCanvas = Color(0xfff6f6f8);
const _referenceBlue = Color(0xff2454aa);
const _referenceBlueSurface = Color(0xffeaf0ff);
const _referenceRose = Color(0xfffff0f2);

Widget _referenceIcon(String asset, {double size = 16, Color? color}) {
  return Image.asset(
    'assets/media/$asset.png',
    package: 'maqtoop_ui',
    width: size,
    height: size,
    color: color,
    excludeFromSemantics: true,
  );
}

Widget _referencePanel({
  required Widget child,
  double radius = 14,
  EdgeInsetsGeometry padding = const EdgeInsets.all(10),
}) {
  return Container(
    padding: padding,
    decoration: BoxDecoration(
      color: Colors.white,
      border: Border.all(color: _referenceBorder),
      borderRadius: BorderRadius.circular(radius),
    ),
    child: child,
  );
}

const _referenceHeading = TextStyle(
  fontSize: 13,
  fontWeight: FontWeight.w700,
  color: _referenceInk,
);

const _referenceBody = TextStyle(fontSize: 11, color: _referenceInk);
const _referenceCaption = TextStyle(fontSize: 10, color: _referenceMuted);

InputDecoration _referenceField({String? label, String? hint, Widget? icon}) {
  final border = OutlineInputBorder(
    borderRadius: BorderRadius.circular(9),
    borderSide: const BorderSide(color: Color(0xffdedfe6)),
  );
  return InputDecoration(
    labelText: label,
    hintText: hint,
    prefixIcon: icon,
    prefixIconConstraints: const BoxConstraints(minWidth: 36, minHeight: 36),
    isDense: true,
    filled: true,
    fillColor: Colors.white,
    contentPadding: const EdgeInsets.symmetric(horizontal: 10, vertical: 10),
    border: border,
    enabledBorder: border,
  );
}

Widget _referencePrimary(String label, VoidCallback? onPressed) {
  return FilledButton(
    style: FilledButton.styleFrom(
      backgroundColor: _accentRed,
      visualDensity: VisualDensity.compact,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
      minimumSize: const Size.fromHeight(36),
      textStyle: const TextStyle(fontSize: 11, fontWeight: FontWeight.w700),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
    ),
    onPressed: onPressed,
    child: Text(label, textAlign: TextAlign.center),
  );
}

Future<T?> _showCustomerSheet<T>({
  required BuildContext context,
  required WidgetBuilder builder,
}) {
  return showModalBottomSheet<T>(
    context: context,
    useSafeArea: true,
    isScrollControlled: true,
    backgroundColor: Colors.white,
    barrierColor: const Color(0x5e171a22),
    constraints: const BoxConstraints(maxWidth: 440),
    clipBehavior: Clip.antiAlias,
    shape: const RoundedRectangleBorder(
      borderRadius: BorderRadius.vertical(top: Radius.circular(19)),
    ),
    builder: (sheetContext) => SafeArea(
      top: false,
      child: Padding(
        padding: EdgeInsets.only(
          bottom: MediaQuery.viewInsetsOf(sheetContext).bottom,
        ),
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(13, 11, 13, 13),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Center(
                child: Container(
                  width: 29,
                  height: 4,
                  decoration: BoxDecoration(
                    color: const Color(0xffced0d7),
                    borderRadius: BorderRadius.circular(4),
                  ),
                ),
              ),
              const SizedBox(height: 8),
              builder(sheetContext),
            ],
          ),
        ),
      ),
    ),
  );
}

class _CustomerFormPage extends StatelessWidget {
  const _CustomerFormPage({
    required this.title,
    required this.children,
    required this.submitLabel,
    required this.onSubmit,
    this.formKey,
  });

  final String title;
  final List<Widget> children;
  final String submitLabel;
  final void Function(BuildContext context) onSubmit;
  final GlobalKey<FormState>? formKey;

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: _referenceCanvas,
      appBar: AppBar(
        elevation: 0,
        backgroundColor: Colors.white,
        toolbarHeight: 46,
        centerTitle: true,
        title: Text(title, style: _referenceHeading),
        leading: IconButton(
          tooltip: MaterialLocalizations.of(context).backButtonTooltip,
          onPressed: () => Navigator.pop(context),
          icon: _referenceIcon('02ff1ecf81e1d4da4615', color: _referenceInk),
        ),
      ),
      body: SafeArea(
        top: false,
        bottom: false,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 440),
            child: Form(
              key: formKey,
              child: ListView(
                padding: const EdgeInsets.all(11),
                children: children,
              ),
            ),
          ),
        ),
      ),
      bottomNavigationBar: DecoratedBox(
        decoration: const BoxDecoration(
          color: Colors.white,
          border: Border(top: BorderSide(color: _referenceBorder)),
        ),
        child: SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 5),
            child: Center(
              heightFactor: 1,
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 418),
                child: _referencePrimary(submitLabel, () => onSubmit(context)),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

Widget _referenceLabeledPanel(String label, Widget child) => _referencePanel(
  child: Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      Text(label, style: _referenceHeading),
      const SizedBox(height: 6),
      child,
    ],
  ),
);

Widget _referenceRow({
  required String title,
  String? subtitle,
  Widget? leading,
  Widget? trailing,
}) => Row(
  children: [
    if (leading != null) ...[leading, const SizedBox(width: 7)],
    Expanded(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(title, style: _referenceHeading),
          if (subtitle != null) Text(subtitle, style: _referenceCaption),
        ],
      ),
    ),
    if (trailing != null) ...[const SizedBox(width: 7), trailing],
  ],
);

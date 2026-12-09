import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

import 'src/app.dart';

void main() => runApp(
  MaqtoopInterfaces(role: 'merchant', liveBuilder: (_) => const MyApp()),
);

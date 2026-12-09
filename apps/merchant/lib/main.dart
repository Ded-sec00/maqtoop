import 'dart:io';

import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

import 'src/app.dart';
export 'src/app.dart' show MyApp;

void main() => runApp(
  Platform.isWindows
      ? const MyApp()
      : MaqtoopInterfaces(role: 'merchant', liveBuilder: (_) => const MyApp()),
);

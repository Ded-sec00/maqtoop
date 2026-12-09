import 'dart:io';

import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

import 'src/app.dart';
export 'src/app.dart' show MyApp;

const _liveHome = bool.fromEnvironment('MAQTOOP_LIVE_HOME', defaultValue: false);

void main() => runApp(
  Platform.isWindows || _liveHome
      ? const MyApp()
      : MaqtoopInterfaces(role: 'merchant', liveBuilder: (_) => const MyApp()),
);

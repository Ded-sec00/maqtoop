import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

import 'src/app.dart';

const _liveHome = bool.fromEnvironment('MAQTOOP_LIVE_HOME', defaultValue: false);

void main() => runApp(
  _liveHome
      ? const CustomerLiveApp()
      : MaqtoopInterfaces(
          role: 'customer',
          liveBuilder: (_) => const CustomerLiveApp(),
        ),
);

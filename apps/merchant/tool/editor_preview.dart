// Explicit developer-only preview against the isolated synthetic sandbox.
// The normal production entry point never reads credentials or auto-signs in.
import 'dart:convert';
import 'dart:io';

import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final path = Platform.environment['MAQTOOP_MERCHANT_RUNTIME'];
  if (path == null || path.isEmpty) {
    throw StateError(
      'Private synthetic runtime required for the developer preview.',
    );
  }
  final runtime =
      jsonDecode(await File(path).readAsString()) as Map<String, dynamic>;
  final apiUrl = Uri.parse(runtime['apiUrl'] as String);
  if (!const ['127.0.0.1', 'localhost', '::1'].contains(apiUrl.host)) {
    throw StateError('Developer preview requires a loopback synthetic API.');
  }
  final owner = MerchantController(MerchantApi(apiUrl));
  final merchant = runtime['merchant'] as Map<String, dynamic>;
  await owner.login(
    merchant['loginName'] as String,
    merchant['password'] as String,
  );
  if (!owner.signedIn) throw StateError('Synthetic preview sign-in failed.');
  await owner.selectBranch(
    owner.branches.firstWhere((b) => b.id == runtime['branchId']),
  );
  runApp(MyApp(controller: owner));
}

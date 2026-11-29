import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';
import 'package:maqtoop_merchant/src/draft_editor_panel.dart';

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets(
    'Windows creates edits private images and submits internal review',
    (tester) async {
      const defined = String.fromEnvironment('MAQTOOP_TEST_RUNTIME');
      final path = Platform.environment['MAQTOOP_MERCHANT_RUNTIME'] ?? defined;
      expect(
        path.isNotEmpty,
        true,
        reason: 'A private isolated runtime is required.',
      );
      final runtime =
          jsonDecode(await File(path).readAsString()) as Map<String, dynamic>;
      final owner = MerchantController(
        MerchantApi(Uri.parse(runtime['apiUrl'] as String)),
        heartbeat: const Duration(days: 1),
      );
      final controlClient = HttpClient()
        ..connectionTimeout = const Duration(seconds: 10);
      Future<Map<String, dynamic>> control(
        String endpoint, {
        String method = 'POST',
      }) async {
        final request = await controlClient.openUrl(
          method,
          Uri.parse('${runtime['controlUrl']}$endpoint'),
        );
        request.headers.set(
          'authorization',
          'Bearer ${runtime['controlToken']}',
        );
        final response = await request.close().timeout(
          const Duration(seconds: 20),
        );
        expect(
          response.statusCode,
          200,
          reason: 'Isolated fixture control failed',
        );
        return jsonDecode(await utf8.decoder.bind(response).join())
            as Map<String, dynamic>;
      }

      Future<void> waitFor(bool Function() ready) async {
        var reached = false;
        await tester.runAsync(() async {
          final deadline = DateTime.now().add(const Duration(seconds: 25));
          while (!ready() && DateTime.now().isBefore(deadline)) {
            await Future<void>.delayed(const Duration(milliseconds: 30));
          }
          reached = ready();
        });
        expect(
          reached,
          true,
          reason: 'Native editor state did not reach the expected result.',
        );
        await tester.pumpAndSettle();
      }

      Future<void> tap(String key) async {
        final found = find.byKey(Key(key));
        await tester.ensureVisible(found);
        await tester.pumpAndSettle();
        expect(found.hitTestable(), findsOneWidget);
        await tester.tap(found);
        await tester.pump();
      }

      Future<void> fill(String key, String value) async {
        await tester.ensureVisible(find.byKey(Key(key)));
        await tester.pumpAndSettle();
        await tester.enterText(find.byKey(Key(key)), value);
        await tester.pump();
      }

      Future<void> enter() async {
        final merchant = runtime['merchant'] as Map<String, dynamic>;
        await tester.enterText(
          find.byKey(const Key('loginName')),
          merchant['loginName'] as String,
        );
        await tester.enterText(
          find.byKey(const Key('password')),
          merchant['password'] as String,
        );
        await tap('signIn');
        await waitFor(
          () => owner.signedIn && !owner.branchBusy && !owner.loginBusy,
        );
        await tap('branch-1');
        await waitFor(() => !owner.listBusy);
      }

      try {
        await control('/reset');
        final before = await control('/counts', method: 'GET');
        final png = await File(runtime['pngPath'] as String).readAsBytes();
        // Automated native flow injects selected synthetic bytes. The actual OS
        // file dialog is inspected separately; this is not claimed as dialog QA.
        await tester.pumpWidget(
          MyApp(
            controller: owner,
            imagePicker: () async => PickedDraftImage(png, 'image/png'),
          ),
        );
        await tester.pumpAndSettle();
        await enter();
        await tap('newDraft');
        await tester.pumpAndSettle();
        final editor = tester
            .widget<DraftEditorPanel>(find.byType(DraftEditorPanel))
            .editor;
        for (final entry in {
          'brand': 'Synthetic',
          'model': 'WindowsDraft',
          'storageGb': '128',
          'ramGb': '8',
          'color': 'أسود',
          'suggestedTitle': 'جوال تجريبي من Windows',
          'description': 'بيانات مصطنعة لاختبار تحرير المسودة',
          'supplyAmount': '54000.25',
          'initialQuantity': '1',
        }.entries) {
          await fill('editor-${entry.key}', entry.value);
        }
        await tap('editor-upload');
        await waitFor(
          () =>
              !editor.busy &&
              !owner.nativeFileDialogOpen &&
              editor.images.isNotEmpty,
        );
        expect(editor.saved, isNull);
        await tap('editor-save');
        await waitFor(() => !editor.busy && editor.saved != null);
        expect(editor.hasPending, false);
        final id = editor.saved!.id;
        final initialVersion = editor.saved!.version;
        expect(editor.saved!.mediaIds.length, 1);
        final afterCreate = await control('/counts', method: 'GET');
        expect(afterCreate['submission'], (before['submission'] as num) + 1);
        expect(afterCreate['media_asset'], (before['media_asset'] as num) + 1);
        await fill('editor-model', 'WindowsEdited');
        await tap('editor-save');
        await waitFor(
          () => !editor.busy && editor.saved!.version > initialVersion,
        );
        expect(editor.saved!.id, id);
        expect(editor.saved!.content['model'], 'WindowsEdited');
        expect(editor.dirty, false);
        await tap('editor-submit');
        await waitFor(
          () => !editor.busy && editor.saved!.state == 'pending_review',
        );
        expect(editor.canSubmit, false);
        await tap('editor-withdraw');
        await waitFor(() => !editor.busy && editor.saved!.state == 'withdrawn');
        await fill('editor-description', 'إعادة تعديل بعد سحب المراجعة');
        await tap('editor-save');
        await waitFor(() => !editor.busy && editor.saved!.state == 'draft');
        await control('/revoke-branch');
        await fill('editor-model', 'Forbidden should not persist');
        await tap('editor-save');
        await waitFor(() => !editor.active);
        expect(editor.content, isEmpty);
        expect(editor.images, isEmpty);
        await control('/grant-branch');
        await tester.runAsync(owner.refresh);
        await tester.pumpAndSettle();
        await tap('branch-1');
        await waitFor(() => !owner.listBusy);
        await tap('newDraft');
        await tester.pumpAndSettle();
        final expiredEditor = tester
            .widget<DraftEditorPanel>(find.byType(DraftEditorPanel))
            .editor;
        for (final entry in {
          'brand': 'Synthetic',
          'model': 'Expired',
          'storageGb': '128',
          'ramGb': '8',
          'color': 'black',
          'suggestedTitle': 'Expired synthetic draft',
          'description': 'Must never be saved',
          'supplyAmount': '54000',
          'initialQuantity': '1',
        }.entries) {
          await fill('editor-${entry.key}', entry.value);
        }
        final beforeExpired = await control('/counts', method: 'GET');
        await control('/expire-session');
        await tap('editor-save');
        await waitFor(() => !owner.signedIn);
        expect(expiredEditor.content, isEmpty);
        expect(find.byKey(const Key('loginName')), findsOneWidget);
        final afterExpired = await control('/counts', method: 'GET');
        expect(afterExpired['submission'], beforeExpired['submission']);
        final invariants = await control('/invariants', method: 'GET');
        expect(invariants['publicationBlocked'], true);
        expect(invariants['stockMoneyUnchanged'], true);
        expect(find.text('شراء'), findsNothing);
        expect(find.text('اعتماد ونشر'), findsNothing);
      } finally {
        await tester.pumpWidget(const SizedBox.shrink());
        owner.dispose();
        controlClient.close(force: true);
      }
    },
  );
}

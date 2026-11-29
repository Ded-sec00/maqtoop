import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';
import 'package:maqtoop_merchant/src/draft_editor.dart';
import 'package:maqtoop_merchant/src/draft_editor_panel.dart';

const _branch = BranchOption(id: '1', label: 'فرع تجريبي');
const _content = <String, dynamic>{
  'category': 'phone',
  'condition': 'new',
  'currency': 'YER',
  'brand': 'Example',
  'model': 'A',
  'storageGb': 128,
  'ramGb': 8,
  'color': 'black',
  'suggestedTitle': 'Example A',
  'description': 'Synthetic handset',
  'supplyAmount': '54000.25',
  'initialQuantity': 1,
  'proposedWarranty': '',
  'mediaAssetIds': <String>[],
};

class _Api extends MerchantApi {
  _Api() : super(Uri.parse('http://localhost'));
  Future<DraftItem> Function(Map<String, dynamic>)? saveResult;
  Map<String, dynamic>? written;
  DraftItem current = const DraftItem(
    id: 'd',
    branchId: '1',
    state: 'draft',
    version: 1,
    revision: 1,
    content: _content,
  );
  @override
  Future<Session> login(String loginName, String password) async => Session(
    token: 't',
    expiresAt: DateTime.now().add(const Duration(hours: 1)),
    loginName: 'synthetic',
    role: 'merchant',
    accountId: 'a',
  );
  @override
  Future<Map<String, dynamic>> me(String token) async => {
    'role': 'merchant',
    'accountId': 'a',
  };
  @override
  Future<PageData<BranchOption>> branches(
    String token, {
    String q = '',
    String? cursor,
  }) async => const PageData(items: [_branch], hasMore: false);
  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) async => const PageData(items: [], hasMore: false);
  @override
  Future<DraftItem> detail(String token, String id) async => current;
  @override
  Future<DraftItem> createDraft(
    String token,
    Map<String, dynamic> content, {
    required String key,
  }) async {
    written = content;
    return saveResult?.call(content) ?? current;
  }

  @override
  Future<DraftItem> updateDraft(
    String token,
    String id,
    Map<String, dynamic> content, {
    required int expectedVersion,
    required String key,
  }) => createDraft(token, content, key: key);
  @override
  Future<void> logout(String token) async {}
}

void main() {
  late _Api api;
  late MerchantController owner;
  late DraftEditorController editor;
  Future<void> setup({DraftItem? initial}) async {
    api = _Api();
    owner = MerchantController(api);
    await owner.login('synthetic', 'synthetic');
    await owner.selectBranch(_branch);
    editor = DraftEditorController(
      owner: owner,
      branchId: '1',
      initial: initial,
    );
    addTearDown(() {
      editor.dispose();
      owner.dispose();
    });
  }

  Future<void> show(
    WidgetTester tester, {
    Future<PickedDraftImage?> Function()? picker,
  }) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Directionality(
          textDirection: TextDirection.rtl,
          child: Scaffold(
            body: DraftEditorPanel(
              editor: editor,
              onClose: () {},
              pickImage: picker,
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
  }

  Future<void> tap(WidgetTester tester, String key) async {
    await tester.ensureVisible(find.byKey(Key(key)));
    await tester.tap(find.byKey(Key(key)));
    await tester.pumpAndSettle();
  }

  testWidgets('invalid form cannot save; positive decimal stays exact text', (
    tester,
  ) async {
    await setup();
    await show(tester);
    await tap(tester, 'editor-save');
    expect(api.written, isNull);
    expect(find.text('أدخل نصًا من 1 إلى 200 حرف.'), findsWidgets);
    for (final field in ['brand', 'model', 'color', 'suggestedTitle']) {
      await tester.enterText(find.byKey(Key('editor-$field')), 'Example');
    }
    await tester.enterText(
      find.byKey(const Key('editor-description')),
      'Synthetic handset',
    );
    for (final field in ['storageGb', 'ramGb', 'initialQuantity']) {
      await tester.enterText(find.byKey(Key('editor-$field')), '1');
    }
    await tester.enterText(
      find.byKey(const Key('editor-supplyAmount')),
      '123456789012345678.12345678',
    );
    await tap(tester, 'editor-save');
    expect(api.written?['supplyAmount'], '123456789012345678.12345678');
    expect(api.written?['storageGb'], 1);
  });

  testWidgets(
    'review requires a saved clean form and pending review is read only',
    (tester) async {
      await setup(
        initial: const DraftItem(
          id: 'd',
          branchId: '1',
          state: 'pending_review',
          version: 1,
          revision: 1,
          content: _content,
        ),
      );
      await show(tester);
      expect(
        tester
            .widget<TextFormField>(find.byKey(const Key('editor-brand')))
            .enabled,
        false,
      );
      expect(
        tester
            .widget<FilledButton>(find.byKey(const Key('editor-submit')))
            .onPressed,
        isNull,
      );
      expect(find.byKey(const Key('editor-withdraw')), findsOneWidget);
    },
  );

  testWidgets('narrow form with large text scrolls without overflow', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(360, 760);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    tester.platformDispatcher.textScaleFactorTestValue = 1.5;
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    await setup();
    await show(tester);
    await tester.ensureVisible(find.byKey(const Key('editor-save')));
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'empty description and noncanonical decimal are rejected before sending',
    (tester) async {
      await setup(initial: apiPlaceholder());
      await show(tester);
      await tester.enterText(find.byKey(const Key('editor-description')), '  ');
      await tap(tester, 'editor-save');
      expect(api.written, isNull);
      expect(find.text('أدخل وصفًا من 1 إلى 4000 حرف.'), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('editor-description')),
        'Synthetic handset',
      );
      await tester.enterText(
        find.byKey(const Key('editor-supplyAmount')),
        '01.25',
      );
      await tap(tester, 'editor-save');
      expect(api.written, isNull);
      expect(
        find.text('أدخل سعرًا موجبًا حتى 18 خانة و8 خانات عشرية.'),
        findsOneWidget,
      );
    },
  );

  testWidgets('editing a saved draft disables review until explicit save', (
    tester,
  ) async {
    await setup(initial: apiPlaceholder());
    await show(tester);
    expect(
      tester
          .widget<FilledButton>(find.byKey(const Key('editor-submit')))
          .onPressed,
      isNotNull,
    );
    await tester.enterText(find.byKey(const Key('editor-model')), 'B');
    await tester.pump();
    expect(
      tester
          .widget<FilledButton>(find.byKey(const Key('editor-submit')))
          .onPressed,
      isNull,
    );
    expect(api.written, isNull);
    await tap(tester, 'editor-save');
    expect(api.written?['model'], 'B');
  });

  testWidgets(
    'unknown save result freezes form and close until same operation retry',
    (tester) async {
      await setup(initial: apiPlaceholder());
      api.saveResult = (_) async => throw const ApiException(
        code: 'CONNECTION_FAILED',
        message: 'تعذر الاتصال',
      );
      await show(tester);
      await tester.enterText(find.byKey(const Key('editor-model')), 'B');
      await tap(tester, 'editor-save');
      expect(
        tester
            .widget<TextFormField>(find.byKey(const Key('editor-model')))
            .enabled,
        false,
      );
      expect(
        tester
            .widget<IconButton>(find.byKey(const Key('editor-close')))
            .onPressed,
        isNull,
      );
      expect(find.byKey(const Key('editor-retry')), findsOneWidget);
      api.saveResult = (_) async => api.current;
      await tap(tester, 'editor-retry');
      expect(find.byKey(const Key('editor-retry')), findsNothing);
      expect(
        tester
            .widget<TextFormField>(find.byKey(const Key('editor-model')))
            .enabled,
        true,
      );
    },
  );

  testWidgets('version conflict reload asks before discarding local changes', (
    tester,
  ) async {
    await setup(initial: apiPlaceholder());
    api.saveResult = (_) async => throw const ApiException(
      status: 409,
      code: 'VERSION_CONFLICT',
      message: 'تغيرت النسخة',
    );
    await show(tester);
    await tester.enterText(find.byKey(const Key('editor-model')), 'B');
    await tap(tester, 'editor-save');
    await tap(tester, 'editor-reload');
    await tester.tap(find.text('إلغاء'));
    await tester.pumpAndSettle();
    expect(editor.content['model'], 'B');
    await tap(tester, 'editor-reload');
    await tester.tap(find.byKey(const Key('editor-confirm-reload')));
    await tester.pumpAndSettle();
    expect(editor.content['model'], 'A');
    expect(
      tester
          .widget<TextFormField>(find.byKey(const Key('editor-model')))
          .controller!
          .text,
      'A',
    );
  });

  testWidgets(
    'security purge clears editable text and rejects a late chosen image',
    (tester) async {
      await setup(initial: apiPlaceholder());
      final chosen = Completer<PickedDraftImage?>();
      await show(tester, picker: () => chosen.future);
      await tester.ensureVisible(find.byKey(const Key('editor-upload')));
      await tester.tap(find.byKey(const Key('editor-upload')));
      await tester.pump();
      await owner.logout();
      await tester.pump();
      chosen.complete(
        PickedDraftImage(
          Uint8List.fromList([137, 80, 78, 71, 13, 10, 26, 10]),
          'image/png',
        ),
      );
      await tester.pumpAndSettle();
      expect(find.byType(TextFormField), findsNothing);
      expect(find.text('Example'), findsNothing);
      expect(editor.images, isEmpty);
      expect(tester.takeException(), isNull);
    },
  );
}

DraftItem apiPlaceholder() => const DraftItem(
  id: 'd',
  branchId: '1',
  state: 'draft',
  version: 1,
  revision: 1,
  content: _content,
);

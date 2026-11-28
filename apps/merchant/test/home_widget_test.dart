import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';

class LayoutApi extends MerchantApi {
  LayoutApi() : super(Uri.parse('https://layout.example'));
  @override
  Future<Session> login(String user, String password) async => Session(
    token: 'synthetic-session-only',
    expiresAt: DateTime.now().add(const Duration(hours: 1)),
    loginName: user,
    role: 'merchant',
    accountId: 'synthetic',
  );
  @override
  Future<Map<String, dynamic>> me(String token) async => {
    'role': 'merchant',
    'accountId': 'synthetic',
  };
  @override
  Future<PageData<BranchOption>> branches(
    String token, {
    String q = '',
    String? cursor,
  }) async => const PageData(
    items: [BranchOption(id: '1', label: 'الفرع 1')],
    hasMore: false,
  );
  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) async => PageData(items: [item], hasMore: false);
  final item = const DraftItem(
    id: 'sample',
    branchId: '1',
    state: 'draft',
    version: 1,
    revision: 1,
    content: {
      'suggestedTitle': 'جوال تجريبي',
      'brand': 'Synthetic',
      'model': 'Phone',
      'storageGb': 128,
      'ramGb': 8,
      'color': 'أسود',
      'description': 'بيانات مصطنعة لاختبار توزيع الشاشة.',
      'supplyAmount': '54000.25',
      'initialQuantity': 1,
      'mediaAssetIds': <String>[],
    },
  );
  @override
  Future<DraftItem> detail(String token, String id) async => item;
  @override
  Future<void> logout(String token) async {}
}

void main() {
  for (final size in [const Size(1280, 800), const Size(600, 800)]) {
    testWidgets(
      'authorized read layout and navigation at width ${size.width}',
      (tester) async {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final controller = MerchantController(LayoutApi());
        try {
          await controller.login(List.filled(80, 'm').join(), 'synthetic-only');
          await tester.pumpWidget(MyApp(controller: controller));
          await tester.tap(find.byKey(const Key('branch-1')));
          await tester.pumpAndSettle();
          expect(find.text('جوال تجريبي'), findsOneWidget);
          await tester.tap(find.byKey(const Key('draft-sample')));
          await tester.pumpAndSettle();
          expect(find.byKey(const Key('detailPane')), findsOneWidget);
          expect(find.textContaining('54000.25'), findsOneWidget);
          expect(find.text('شراء'), findsNothing);
          expect(tester.takeException(), isNull);
          await tester.tap(find.byKey(const Key('closeDetail')));
          await tester.pumpAndSettle();
          expect(controller.detail, isNull);
        } finally {
          await tester.pumpWidget(const SizedBox.shrink());
          controller.dispose();
        }
      },
    );
  }
}

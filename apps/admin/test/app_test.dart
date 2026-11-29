import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_admin/src/app.dart';
import 'package:maqtoop_admin/src/controller.dart';
import 'package:maqtoop_admin/src/api.dart';
import 'package:material_ui/material_ui.dart';

import 'test_support.dart';

import 'dart:async';

class SearchOptionsApi extends FakeApi {
  @override
  Future<PageData<MerchantOption>> merchants(
    String token, {
    String q = '',
    String? cursor,
  }) async => q == 'none'
      ? const PageData(items: [], hasMore: false)
      : super.merchants(token, q: q, cursor: cursor);
  @override
  Future<PageData<BranchOption>> branches(
    String token,
    String merchantId, {
    String q = '',
    String? cursor,
  }) async => q == 'none'
      ? const PageData(items: [], hasMore: false)
      : super.branches(token, merchantId, q: q, cursor: cursor);
}

void main() {
  testWidgets(
    'review queue is visible without scrolling past advanced filters',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 720);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final c = AdminController(FakeApi(), heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await tester.pumpWidget(AdminApp(controller: c));
      expect(
        find.byKey(const Key('draft-open-d1')).hitTestable(),
        findsOneWidget,
      );
      expect(find.text('بحث التجار'), findsNothing);
    },
  );
  testWidgets(
    'searching options does not mislabel active merchant or branch filter',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 1100);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final c = AdminController(
        SearchOptionsApi(),
        heartbeat: const Duration(days: 1),
      );
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await c.selectMerchant(c.merchants.first);
      await c.selectBranch(c.branches.first);
      await c.loadMerchants(q: 'none');
      await c.loadBranches(q: 'none');
      await tester.pumpWidget(AdminApp(controller: c));
      final filters = tester
          .widgetList<DropdownButtonFormField<String>>(
            find.byType(DropdownButtonFormField<String>),
          )
          .toList();
      expect(filters[1].initialValue, '1');
      expect(filters[2].initialValue, '1');
    },
  );
  testWidgets('comparison distinguishes absent content from explicit null', (
    tester,
  ) async {
    final c = AdminController(FakeApi(), heartbeat: const Duration(days: 1));
    addTearDown(c.dispose);
    await c.login('admin', 'p');
    await c.openDetail(c.drafts.first);
    c.comparison = {
      'from': {'revision': 1, 'content': {}},
      'to': {
        'revision': 2,
        'content': {'proposedWarranty': null},
      },
      'changes': [
        {
          'field': 'proposedWarranty',
          'before': null,
          'after': null,
          'beforePresent': false,
          'afterPresent': true,
        },
      ],
      'media': {'added': [], 'removed': []},
    };
    await tester.pumpWidget(AdminApp(controller: c));
    await tester.tap(find.byKey(const Key('compare-tab')));
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.textContaining('قبل:'),
      250,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.textContaining('قبل: الحقل غير موجود'), findsOneWidget);
    expect(find.textContaining('بعد: قيمة فارغة'), findsOneWidget);
  });
  testWidgets(
    'inactive during login cancels installation of the delayed session',
    (tester) async {
      final api = FakeApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      final me = Completer<Map<String, dynamic>>();
      api.check = () => me.future;
      await tester.pumpWidget(AdminApp(controller: c));
      final login = c.login('admin', 'p');
      await tester.pump();
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
      await tester.pump();
      me.complete({'role': 'admin', 'accountId': 'admin'});
      await login;
      await tester.pump();
      expect(c.signedIn, isFalse);
      expect(c.drafts, isEmpty);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
      await tester.pump();
    },
  );
  testWidgets('review needs reason and preview before a single confirmation', (
    tester,
  ) async {
    final api = FakeApi();
    final c = AdminController(api, heartbeat: const Duration(days: 1));
    addTearDown(c.dispose);
    await c.login('admin', 'p');
    await c.openDetail(c.drafts.first);
    final result = Completer<DraftItem>();
    var calls = 0;
    api.decisionCall = (intent) {
      calls++;
      expect(intent.decision, 'reject');
      expect(intent.reason, 'Missing back image');
      return result.future;
    };
    await tester.pumpWidget(AdminApp(controller: c));
    await tester.scrollUntilVisible(
      find.byKey(const Key('decision-reject')),
      300,
      scrollable: find.byType(Scrollable).first,
    );
    await tester.tap(find.byKey(const Key('decision-reject')));
    await tester.pump();
    expect(find.text('لن يمكن تعديل هذه المسودة بعد رفضها.'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.byKey(const Key('decision-preview')),
      250,
      scrollable: find.byType(Scrollable).first,
    );
    await tester.tap(find.byKey(const Key('decision-preview')));
    await tester.pump();
    expect(find.text('اكتب سبب القرار'), findsOneWidget);
    expect(calls, 0);
    await tester.enterText(
      find.byKey(const Key('decision-reason')),
      'Missing back image',
    );
    await tester.tap(find.byKey(const Key('decision-preview')));
    await tester.pump();
    expect(find.text('معاينة ما سيظهر للتاجر'), findsOneWidget);
    expect(calls, 0);
    await tester.scrollUntilVisible(
      find.byKey(const Key('decision-confirm')),
      250,
      scrollable: find.byType(Scrollable).first,
    );
    await tester.tap(find.byKey(const Key('decision-confirm')));
    await tester.pump();
    expect(calls, 1);
    expect(c.pendingDecision, isNotNull);
    expect(
      tester
          .widget<FilledButton>(find.byKey(const Key('decision-retry')))
          .onPressed,
      isNull,
    );
    result.complete(
      const DraftItem(
        id: 'd1',
        branchId: '1',
        state: 'rejected',
        version: 4,
        revision: 2,
        content: {},
      ),
    );
    await tester.pumpAndSettle();
    expect(c.detail?.state, 'rejected');
    expect(find.byKey(const Key('decision-confirm')), findsNothing);
    await c.logout();
    await tester.pump();
    expect(find.text('Missing back image'), findsNothing);
  });
  testWidgets('admin login is internal and cannot publish', (tester) async {
    await tester.pumpWidget(const AdminApp());
    expect(find.text('دخول الإدارة'), findsWidgets);
    expect(find.text('اسم الدخول'), findsOneWidget);
    expect(find.text('كلمة المرور'), findsOneWidget);
    expect(find.textContaining('النشر والبيع متوقفان'), findsOneWidget);
    expect(find.text('اعتماد ونشر'), findsNothing);
  });
  testWidgets(
    'suspended unknown decision remains reachable for exact retry after verification',
    (tester) async {
      final api = FakeApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await c.openDetail(c.drafts.first);
      api.decisionCall = (_) async =>
          throw const ApiException(code: 'CONNECTION_FAILED', message: 'lost');
      await c.decide('reject', 'Missing image');
      await tester.pumpWidget(AdminApp(controller: c));
      c.suspend();
      await tester.pump();
      expect(find.text('Phone'), findsNothing);
      await c.resume();
      await tester.pump();
      expect(find.byKey(const Key('decision-retry')), findsOneWidget);
    },
  );
}

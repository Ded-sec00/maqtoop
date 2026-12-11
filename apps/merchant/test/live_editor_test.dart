import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';
import 'package:maqtoop_merchant/src/draft_editor.dart';

import 'editor_test_support.dart';

void main() {
  final runtimePath = Platform.environment['MAQTOOP_MERCHANT_RUNTIME'];
  final enabled = runtimePath != null && runtimePath.isNotEmpty;
  late EditorFixture fixture;
  late MerchantApi api;
  String key(String operation) =>
      'editor-$operation-${DateTime.now().microsecondsSinceEpoch}';
  Matcher status(int value) => throwsA(
    isA<ApiException>().having((e) => e.status, 'HTTP status', value),
  );
  setUp(() async {
    if (!enabled) return;
    fixture = EditorFixture(
      Map<String, dynamic>.from(
        jsonDecode(await File(runtimePath).readAsString()) as Map,
      ),
    );
    api = fixture.api;
    await fixture.control('/reset');
  });
  tearDown(() async {
    if (!enabled) return;
    await fixture.control('/reset');
    api.close();
    fixture.close();
  });

  test('real HTTP create update upload submit withdraw replay has exact PostgreSQL effects', () async {
    final session = await fixture.login(api);
    final token = session.token;
    final content = syntheticContent(fixture.runtime['branchId'] as String);
    final before = await fixture.counts();
    final createKey = key('create');
    final draft = await api.createDraft(token, content, key: createKey);
    expect(
      (await api.createDraft(token, content, key: createKey)).id,
      draft.id,
    );
    await expectLater(
      api.createDraft(token, {...content, 'model': 'Changed'}, key: createKey),
      status(409),
    );
    final bytes = await File(fixture.runtime['pngPath'] as String)
        .readAsBytes();
    final mediaKey = key('media');
    final asset = await api.uploadImage(
      token,
      draft.branchId,
      bytes,
      contentType: 'image/png',
      key: mediaKey,
    );
    expect(
      await api.uploadImage(
        token,
        draft.branchId,
        bytes,
        contentType: 'image/png',
        key: mediaKey,
      ),
      asset,
    );
    expect((await api.image(token, asset)).take(8), [
      137,
      80,
      78,
      71,
      13,
      10,
      26,
      10,
    ]);
    final updatedContent = {
      ...content,
      'model': 'Edited',
      'mediaAssetIds': [asset],
    };
    final updateKey = key('update');
    final updated = await api.updateDraft(
      token,
      draft.id,
      updatedContent,
      expectedVersion: 1,
      key: updateKey,
    );
    expect(updated.version, 2);
    expect(updated.revision, 2);
    expect(
      (await api.revisions(
        token,
        draft.id,
      )).items.map((revision) => revision.number),
      [1, 2],
    );
    final changes = await api.compareRevisions(token, draft.id, 1, 2);
    final model = changes.singleWhere((change) => change.field == 'model');
    expect(model.before, content['model']);
    expect(model.after, 'Edited');
    await expectLater(
      api.revisions(token, fixture.runtime['foreignDraftId'] as String),
      status(403),
    );
    expect(
      (await api.updateDraft(
        token,
        draft.id,
        updatedContent,
        expectedVersion: 1,
        key: updateKey,
      )).version,
      2,
    );
    await expectLater(
      api.updateDraft(
        token,
        draft.id,
        {...updatedContent, 'model': 'Key changed'},
        expectedVersion: 1,
        key: updateKey,
      ),
      status(409),
    );
    final submitKey = key('submit');
    final submitted = await api.submitDraft(
      token,
      draft.id,
      expectedVersion: 2,
      key: submitKey,
    );
    expect(submitted.state, 'pending_review');
    expect(submitted.version, 3);
    expect(
      (await api.submitDraft(
        token,
        draft.id,
        expectedVersion: 2,
        key: submitKey,
      )).version,
      3,
    );
    final withdrawKey = key('withdraw');
    final withdrawn = await api.withdrawDraft(
      token,
      draft.id,
      expectedVersion: 3,
      key: withdrawKey,
    );
    expect(withdrawn.state, 'withdrawn');
    expect(withdrawn.version, 4);
    expect(
      (await api.withdrawDraft(
        token,
        draft.id,
        expectedVersion: 3,
        key: withdrawKey,
      )).version,
      4,
    );
    expectDelta(
      before,
      await fixture.counts(),
      submissions: 1,
      revisions: 2,
      media: 1,
      audits: 5,
    );
    final invariants = await fixture.control('/invariants', method: 'GET');
    expect(invariants['publicationBlocked'], true);
    expect(invariants['stockMoneyUnchanged'], true);
  }, skip: !enabled);

  test(
    'real HTTP rejects foreign branch owner and expired session without writes',
    () async {
      final token = (await fixture.login(api)).token;
      final content = syntheticContent(fixture.runtime['branchId'] as String);
      final before = await fixture.counts();
      await expectLater(
        api.createDraft(token, {
          ...content,
          'branchId': fixture.runtime['foreignBranchId'],
        }, key: key('denied')),
        status(403),
      );
      await expectLater(
        api.updateDraft(
          token,
          fixture.runtime['foreignDraftId'] as String,
          content,
          expectedVersion: 1,
          key: key('foreign'),
        ),
        status(403),
      );
      await fixture.control('/expire-session');
      await expectLater(
        api.createDraft(token, content, key: key('expired')),
        status(401),
      );
      expectDelta(before, await fixture.counts());
    },
    skip: !enabled,
  );

  test(
    'two real sessions race expectedVersion and require explicit reload',
    () async {
      final first = await fixture.login(api), second = await fixture.login(api);
      expect(first.token == second.token, false);
      final content = syntheticContent(fixture.runtime['branchId'] as String);
      final draft = await api.createDraft(
        first.token,
        content,
        key: key('race-create'),
      );
      final before = await fixture.counts();
      Future<Object> update(String token, String model) async {
        try {
          return await api.updateDraft(
            token,
            draft.id,
            {...content, 'model': model},
            expectedVersion: 1,
            key: key(model.replaceAll(' ', '-')),
          );
        } catch (error) {
          return error;
        }
      }

      final results = await Future.wait([
        update(first.token, 'Device A'),
        update(second.token, 'Device B'),
      ]);
      expect(
        results.whereType<DraftItem>().length,
        1,
        reason: results
            .map(
              (r) => r is ApiException
                  ? '${r.status}/${r.code}'
                  : r.runtimeType.toString(),
            )
            .join(', '),
      );
      expect(results.whereType<ApiException>().single.status, 409);
      expect(
        results.whereType<ApiException>().single.code,
        'CATALOG_VERSION_CONFLICT',
      );
      expectDelta(before, await fixture.counts(), revisions: 1, audits: 1);
      final reloaded = await api.detail(second.token, draft.id);
      expect(reloaded.version, 2);
      expect(reloaded.revision, 2);
      final winner = results.whereType<DraftItem>().single;
      expect(reloaded.content['model'], winner.content['model']);
      final resolved = await api.updateDraft(
        second.token,
        draft.id,
        {...content, 'model': 'Explicitly reloaded'},
        expectedVersion: reloaded.version,
        key: key('resolved'),
      );
      expect(resolved.version, 3);
      expectDelta(before, await fixture.counts(), revisions: 2, audits: 2);
    },
    skip: !enabled,
  );

  test(
    'two native editor sessions block stale overwrite until explicit reload',
    () async {
      final firstApi = fixture.api, secondApi = fixture.api;
      final first = MerchantController(
        firstApi,
        heartbeat: const Duration(days: 1),
      );
      final second = MerchantController(
        secondApi,
        heartbeat: const Duration(days: 1),
      );
      DraftEditorController? firstEditor, secondEditor;
      try {
        final account = fixture.runtime['merchant'] as Map;
        final branchId = fixture.runtime['branchId'] as String;
        for (final owner in [first, second]) {
          await owner.login(
            account['loginName'] as String,
            account['password'] as String,
          );
          await owner.selectBranch(
            owner.branches.singleWhere((b) => b.id == branchId),
          );
        }
        final draft = await firstApi.createDraft(
          first.session!.token,
          syntheticContent(branchId),
          key: key('native-race'),
        );
        firstEditor = DraftEditorController(
          owner: first,
          branchId: branchId,
          initial: draft,
        );
        secondEditor = DraftEditorController(
          owner: second,
          branchId: branchId,
          initial: draft,
        );
        firstEditor.setField('model', 'First device wins');
        secondEditor.setField('model', 'Stale second device');
        final before = await fixture.counts();
        await firstEditor.save();
        await secondEditor.save();
        expect(firstEditor.saved?.version, 2);
        expect(secondEditor.conflict, true);
        expect(secondEditor.hasPending, false);
        await secondEditor.save();
        expectDelta(before, await fixture.counts(), revisions: 1, audits: 1);
        await secondEditor.reload();
        expect(secondEditor.conflict, false);
        expect(secondEditor.content['model'], 'First device wins');
        expect(secondEditor.saved?.version, 2);
        secondEditor.setField('model', 'Second device after explicit reload');
        await secondEditor.save();
        expect(secondEditor.saved?.version, 3);
        expectDelta(before, await fixture.counts(), revisions: 2, audits: 2);
      } finally {
        firstEditor?.dispose();
        secondEditor?.dispose();
        first.dispose();
        second.dispose();
      }
    },
    skip: !enabled,
  );

  for (final control in ['/revoke-branch', '/expire-session']) {
    test('PostgreSQL lock wait rechecks $control before write', () async {
      final token = (await fixture.login(api)).token;
      final content = syntheticContent(fixture.runtime['branchId'] as String);
      final draft = await api.createDraft(
        token,
        content,
        key: key('locked-create'),
      );
      final before = await fixture.counts(), requestKey = key('locked');
      await fixture.control(
        '/lock?operation=draft%2Fupdate&id=${draft.id}&key=$requestKey',
      );
      final write = api.updateDraft(
        token,
        draft.id,
        {...content, 'model': 'Must not persist'},
        expectedVersion: 1,
        key: requestKey,
      );
      final assertion = expectLater(
        write,
        status(control == '/expire-session' ? 401 : 403),
      );
      try {
        await fixture.waitForBlockedRequest();
        await fixture.control(control);
      } finally {
        await fixture.control('/unlock');
      }
      await assertion;
      expectDelta(before, await fixture.counts());
      await fixture.control('/reset');
      final fresh = (await fixture.login(api)).token;
      final unchanged = await api.detail(fresh, draft.id);
      expect(unchanged.version, 1);
      expect(unchanged.content['model'], content['model']);
    }, skip: !enabled);
  }

  for (final loss in ['before', 'after']) {
    test(
      'editor retries its immutable intent after real $loss response loss',
      () async {
        final proxy = await ResponseLossProxy.start(
          Uri.parse(fixture.runtime['apiUrl'] as String),
        );
        final proxied = MerchantApi(proxy.uri);
        final owner = MerchantController(
          proxied,
          heartbeat: const Duration(days: 1),
        );
        DraftEditorController? editor;
        try {
          final account = fixture.runtime['merchant'] as Map;
          await owner.login(
            account['loginName'] as String,
            account['password'] as String,
          );
          final branchId = fixture.runtime['branchId'] as String;
          await owner.selectBranch(
            owner.branches.singleWhere((b) => b.id == branchId),
          );
          editor = DraftEditorController(owner: owner, branchId: branchId);
          final content = syntheticContent(branchId);
          for (final entry in content.entries) {
            editor.setField(entry.key, entry.value);
          }
          expect(editor.valid, true);
          final before = await fixture.counts();
          proxy.drop = loss;
          await editor.save();
          expect(editor.hasPending, true);
          expect(editor.saved, isNull);
          expect(editor.error, isNotNull);
          editor.setField('model', 'Forbidden change while outcome unknown');
          expect(editor.content['model'], content['model']);
          await editor.save();
          expect(proxy.mutationKeys.length, 1);
          expectDelta(
            before,
            await fixture.counts(),
            submissions: loss == 'after' ? 1 : 0,
            revisions: loss == 'after' ? 1 : 0,
            audits: loss == 'after' ? 1 : 0,
          );
          await editor.retry();
          expect(editor.hasPending, false);
          expect(editor.saved?.version, 1);
          expect(editor.saved?.content['model'], content['model']);
          expect(proxy.mutationKeys.length, 2);
          expect(proxy.mutationKeys[0], isNotEmpty);
          expect(proxy.mutationKeys[0], proxy.mutationKeys[1]);
          expectDelta(
            before,
            await fixture.counts(),
            submissions: 1,
            revisions: 1,
            audits: 1,
          );
        } finally {
          editor?.dispose();
          owner.dispose();
          await proxy.close();
        }
      },
      skip: !enabled,
    );

    test(
      'real response loss $loss upstream commit replays exact key once',
      () async {
        final proxy = await ResponseLossProxy.start(
          Uri.parse(fixture.runtime['apiUrl'] as String),
        );
        final proxied = MerchantApi(proxy.uri);
        try {
          final token = (await fixture.login(proxied)).token;
          final content = syntheticContent(
                fixture.runtime['branchId'] as String,
              ),
              requestKey = key('loss');
          final before = await fixture.counts();
          proxy.drop = loss;
          await expectLater(
            proxied.createDraft(token, content, key: requestKey),
            throwsA(
              isA<ApiException>().having(
                (e) => e.status,
                'no HTTP response',
                isNull,
              ),
            ),
          );
          expectDelta(
            before,
            await fixture.counts(),
            submissions: loss == 'after' ? 1 : 0,
            revisions: loss == 'after' ? 1 : 0,
            audits: loss == 'after' ? 1 : 0,
          );
          final recovered = await proxied.createDraft(
            token,
            content,
            key: requestKey,
          );
          expect((await proxied.detail(token, recovered.id)).version, 1);
          expect(proxy.mutationKeys, [requestKey, requestKey]);
          expect(proxy.forwardedMutations, loss == 'after' ? 2 : 1);
          expectDelta(
            before,
            await fixture.counts(),
            submissions: 1,
            revisions: 1,
            audits: 1,
          );
        } finally {
          proxied.close();
          await proxy.close();
        }
      },
      skip: !enabled,
    );
  }
}

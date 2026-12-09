import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';
import 'package:maqtoop_merchant/src/draft_editor.dart';

import 'controller_test.dart' show FakeApi, branch, other;

const fields = <String, dynamic>{
  'brand': 'Example',
  'model': 'A',
  'color': 'black',
  'suggestedTitle': 'Phone',
  'description': 'Draft phone',
  'storageGb': 128,
  'ramGb': 8,
  'supplyAmount': '54000.25',
  'initialQuantity': 1,
};

class WriteApi extends FakeApi {
  final calls = <Map<String, dynamic>>[];
  final keys = <String>[];
  Future<DraftItem> Function(Map<String, dynamic>)? write;
  Future<String> Function(Uint8List)? uploadResult;
  final uploaded = <Uint8List>[];
  final uploadKeys = <String>[];
  @override
  Future<String> uploadImage(String token,String branchId,Uint8List bytes,{required String contentType,required String key}) async {
    uploaded.add(bytes);uploadKeys.add(key);
    return uploadResult == null ? 'image-new' : uploadResult!(bytes);
  }
  DraftItem current = const DraftItem(
    id: 'd',
    branchId: '1',
    state: 'draft',
    version: 1,
    revision: 1,
    content: fields,
  );
  @override
  Future<DraftItem> createDraft(
    String token,
    Map<String, dynamic> content, {
    required String key,
  }) async {
    calls.add(content);
    keys.add(key);
    return write == null ? current : write!(content);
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
  Future<DraftItem> detail(String token, String id) async => current;
}

void main() {
  late WriteApi api;
  late MerchantController owner;
  late DraftEditorController e;
  setUp(() async {
    api = WriteApi();
    owner = MerchantController(api);
    await owner.login('a', 'p');
    await owner.selectBranch(branch);
    e = DraftEditorController(owner: owner, branchId: '1');
    fields.forEach(e.setField);
  });
  tearDown(() {
    e.dispose();
    owner.dispose();
  });
  test('new or dirty drafts require explicit save before review', () async {
    expect(e.canSubmit, false);
    await e.submit();
    expect(api.calls, isEmpty);
    await e.save();
    expect(e.canSubmit, true);
    e.setField('brand', 'Changed');
    expect(e.canSubmit, false);
    await e.submit();
    expect(api.calls.length, 1);
  });
  test('description and decimal validation match persisted contract', () {
    e.setField('description', ' ');
    expect(e.valid, false);
    e.setField('description', 'Phone');
    e.setField('supplyAmount', '01.25');
    expect(e.valid, false);
  });
  test('unknown save freezes edits and repeats exact intent once', () async {
    final wait = Completer<DraftItem>();
    api.write = (_) => wait.future;
    final saving = e.save();
    await e.save();
    e.setField('brand', 'Changed');
    expect(api.calls.length, 1);
    expect(e.content['brand'], 'Example');
    wait.completeError(
      const ApiException(status: 503, code: 'HTTP_ERROR', message: 'retry'),
    );
    await saving;
    expect(e.hasPending, true);
    e.setField('brand', 'Changed');
    await e.upload(Uint8List.fromList([1]), contentType: 'image/png');
    expect(e.content['brand'], 'Example');
    api.write = null;
    await e.retry();
    expect(api.keys, [api.keys.first, api.keys.first]);
    expect(api.calls[0], api.calls[1]);
    expect(e.hasPending, false);
    expect(e.saved?.id, 'd');
  });
  test('unknown image upload retains selected bytes and exact retry key', () async {
    final wait=Completer<String>();api.uploadResult=(_) => wait.future;
    final bytes=Uint8List.fromList([1,2,3]);final uploading=e.upload(bytes,contentType:'image/png');bytes[0]=9;
    wait.completeError(const ApiException(code:'CONNECTION_FAILED',message:'connection'));await uploading;
    expect(e.hasPending,true);await e.save();expect(api.calls,isEmpty);
    api.uploadResult=null;await e.retry();expect(api.uploaded.map((x)=>x.toList()),[[1,2,3],[1,2,3]]);expect(api.uploadKeys[0],api.uploadKeys[1]);expect(e.content['mediaAssetIds'],['image-new']);
    final image = e.images['image-new']!;
    expect(identical(image, e.images['image-new']), isTrue,
        reason: 'Image.memory must reuse bytes across rebuilds');
    expect(() => image[0] = 9, throwsUnsupportedError);
  });
  test('current write denial clears owner and private editor',() async {
    api.write=(_) => Future.error(const ApiException(status:403,code:'ACCESS_DENIED',message:'denied'));await e.save();
    expect(owner.selectedBranch,isNull);expect(e.content,isEmpty);expect(e.saved,isNull);expect(e.hasPending,false);
  });
  test('expired owned picker cannot retain or accept private editor',() async {
    e.dispose();await owner.logout();api.expiry=const Duration(milliseconds:50);await owner.login('short','p');await owner.selectBranch(branch);
    e=DraftEditorController(owner:owner,branchId:'1');fields.forEach(e.setField);expect(owner.beginNativeFileDialog(),true);
    await Future<void>.delayed(const Duration(milliseconds:90));expect(owner.nativeFileDialogOpen,false);expect(await owner.endNativeFileDialog(),false);expect(e.content,isEmpty);
  });
  test('late image cannot revive editor after logout',() async {
    e.dispose();e=DraftEditorController(owner:owner,branchId:'1',initial:DraftItem(id:'d',branchId:'1',state:'draft',version:1,revision:1,content:{...fields,'mediaAssetIds':['private']}));
    final wait=Completer<Uint8List>();api.picture=()=>wait.future;final loading=e.loadImages();await owner.logout();wait.complete(Uint8List.fromList([1]));await loading;expect(e.images,isEmpty);expect(e.content,isEmpty);
  });
  test(
    'version conflict requires explicit reload before another write',
    () async {
      api.write = (_) => Future.error(
        const ApiException(
          status: 409,
          code: 'CATALOG_VERSION_CONFLICT',
          message: 'conflict',
        ),
      );
      await e.save();
      expect(e.conflict, true);
      await e.save();
      expect(api.calls.length, 1);
      // A new create cannot reload a nonexistent record; existing record can.
      e.dispose();
      e = DraftEditorController(
        owner: owner,
        branchId: '1',
        initial: api.current,
      );
      e.setField('brand', 'Local');
      await e.save();
      expect(e.conflict, true);
      await e.reload();
      expect(e.conflict, false);
      expect(e.content['brand'], 'Example');
    },
  );
  test('branch change purges private state and ignores late save', () async {
    final wait = Completer<DraftItem>();
    api.write = (_) => wait.future;
    final saving = e.save();
    await owner.selectBranch(other);
    expect(e.content, isEmpty);
    expect(e.images, isEmpty);
    wait.complete(api.current);
    await saving;
    expect(e.saved, isNull);
    expect(e.content, isEmpty);
  });
  test('old account failure cannot clear new session', () async {
    final old = owner.session!;
    await owner.login('new', 'p');
    owner.handleEditorFailure(
      const ApiException(status: 401, code: 'INVALID_SESSION', message: 'old'),
      old,
    );
    expect(owner.session?.loginName, 'new');
    expect(e.content, isEmpty);
  });
  test(
    'owned picker survives inactive but revalidates before acceptance',
    () async {
      expect(owner.beginNativeFileDialog(), true);
      expect(owner.nativeFileDialogOpen, true);
      expect(e.content, isNotEmpty);
      api.role = 'admin';
      expect(await owner.endNativeFileDialog(), false);
      expect(e.content, isEmpty);
      expect(owner.signedIn, false);
    },
  );
  test('normal suspension purges editor', () async {
    owner.suspend();
    expect(e.content, isEmpty);
  });
  test('warranty options validation, add/remove, and save payload', () async {
    for (final entry in fields.entries) {
      e.setField(entry.key, entry.value);
    }
    e.addWarrantyOption();
    expect(e.warrantyOptions.length, 1);
    e.setWarrantyField(0, 'duration', 12);
    e.setWarrantyField(0, 'unit', 'month');
    e.setWarrantyField(0, 'guarantorKind', 'supplier');
    e.setWarrantyField(0, 'guarantorName', 'ضامن تجريبي');
    e.setWarrantyField(0, 'coverage', 'عيوب التصنيع');
    e.setWarrantyField(0, 'exclusions', 'الكسر');
    e.setWarrantyField(0, 'claimProcedure', 'عبر مقطوب');
    e.setWarrantyField(0, 'startTerms', 'عند التسليم');
    e.setWarrantyField(0, 'replacementTerms', 'يكمل المدة');
    expect(e.warrantyValidationError, isNull);
    expect(e.valid, true);
    api.write = (c) async => DraftItem(
      id: 'd',
      branchId: '1',
      state: 'draft',
      version: 1,
      revision: 1,
      content: c,
    );
    await e.save();
    expect(api.calls.last['warrantyOptions'], hasLength(1));
    e.setWarrantyField(0, 'duration', 10000);
    expect(e.warrantyValidationError, isNotNull);
    expect(e.valid, false);
    e.removeWarrantyOption(0);
    expect(e.warrantyOptions, isEmpty);
    expect(e.valid, true);
  });
}

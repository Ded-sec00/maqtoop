const assert = require('node:assert/strict');

module.exports = async function verifyWarranty({db, scalar, request, post, tokens, credentials, login, waitBlocked, route, data, serviceToken}) {
  const year = {
    duration: 1, unit: 'year', coverage: 'عيوب التصنيع', exclusions: 'الكسر أثناء الاستخدام',
    guarantorKind: 'supplier', guarantorName: 'مورد تجريبي خاص',
    claimProcedure: 'يتواصل العميل مع مقطوب ويرفق وصف العيب.',
    startTerms: 'من الاستلام وفق هذا الاتفاق التجريبي', replacementTerms: 'يكمل البديل المدة المتبقية في هذا الخيار.'
  };
  const halfYear = {...year, duration: 6, unit: 'month', replacementTerms: 'تبدأ مدة جديدة وفق شروط هذا الخيار التجريبي.'};
  function expectStatus(response, status) {
    assert.equal(response.status, status, JSON.stringify(response.body));
    return response.body;
  }
  const create = await post(route, {...data, warrantyOptions: [year, halfYear, {duration: 3}]}, tokens.merchant, 'warranty-create');
  const draft = expectStatus(create, 201);
  assert.deepEqual(draft.content.warrantyOptions, [year, halfYear, {duration: 3}]);
  assert.equal(Object.hasOwn(draft, 'warrantyApprovals'), false);
  const merchantPath = route + '/' + draft.id;
  const adminPath = '/v1/admin/catalog/submissions/' + draft.id;
  const approvalPath = adminPath + '/warranty-approvals';
  const approve = (body, key, token = tokens.admin) => post(approvalPath, body, token, key);
  const invalidOptions = [null, {}, Array(13).fill(year), [null], [{...year, unit: 'decade'}],
    [{...year, duration: 0}],[{...year, duration: '1'}],[{...year, guarantorKind: 'automatic'}],
    [{...year, guarantorName: 'x'.repeat(201)}],[{...year, exclusions: 'x'.repeat(2001)}],
    [{...year, saleAmount: '1'}],[{...year, approved: true}]];
  for (const [i, warrantyOptions] of invalidOptions.entries()) {
    expectStatus(await post(route, {...data, warrantyOptions}, tokens.merchant, 'warranty-shape-' + i), 400);
  }
  for (const token of [tokens.other, tokens.coworker, tokens.customer]) {
    expectStatus(await request('GET', merchantPath, token), 403);
  }
  const beforeReview = {expectedVersion: 1, expectedRevision: 1, optionIndex: 0, saleAmount: '55000.50', agreementRef: 'TEST-AGREEMENT-ONLY'};
  expectStatus(await approve(beforeReview, 'warranty-not-pending'), 409);
  const pending = expectStatus(await post(merchantPath + '/submit', {expectedVersion: 1}, tokens.merchant, 'warranty-submit'), 200);
  const body = {...beforeReview, expectedVersion: pending.version};
  for (const token of [tokens.merchant, tokens.coworker, tokens.customer, tokens.courier, serviceToken]) {
    expectStatus(await approve(body, 'warranty-denied', token), 403);
  }
  expectStatus(await approve(body), 400);
  for (const [i, improper] of [
    {optionIndex: -1}, {optionIndex: 3}, {optionIndex: 2}, {saleAmount: '0'}, {saleAmount: 55000.50},
    {saleAmount: '1e5'}, {agreementRef: ' '}, {published: true}
  ].entries()) {
    expectStatus(await approve({...body, ...improper}, 'warranty-input-' + i), 400);
  }
  expectStatus(await approve({...body, expectedRevision: 2}, 'warranty-wrong-revision'), 409);
  const sameKey = 'warranty-approved-once';
  const twins = await Promise.all([approve(body, sameKey), approve(body, sameKey)]);
  const accepted = expectStatus(twins[0], 200);
  assert.deepEqual(twins[0], twins[1]);
  assert.equal(accepted.version, 3);
  assert.equal(accepted.state, 'pending_review');
  assert.equal(accepted.publicationEnabled, false);
  assert.equal(accepted.warrantyApprovals.length, 1);
  const first = accepted.warrantyApprovals[0];
  assert.equal(first.optionIndex, 0);
  assert.equal(first.saleAmount, body.saleAmount);
  assert.equal(first.agreementRef, body.agreementRef);
  assert.equal(await scalar('select count(*)::int from catalog.audit_event where resource=$1 and request_key=$2', [draft.id, sameKey]), 1);
  assert.equal(await scalar('select count(*)::int from catalog.request_result where resource=$1 and request_key=$2', [draft.id, sameKey]), 1);
  expectStatus(await approve({...body, saleAmount: '1'}, sameKey), 409);
  expectStatus(await approve({...body, expectedVersion: 3}, 'warranty-repeat-different-key'), 409);
  const second = {...body, expectedVersion: 3, optionIndex: 1, saleAmount: '54000', agreementRef: 'TEST-SECOND'};
  const peerRace = await Promise.all([approve(second, 'warranty-review-a'), approve(second, 'warranty-review-b', tokens.adminpeer)]);
  assert.deepEqual(peerRace.map(r => r.status).sort(), [200,409]);
  const reread = expectStatus(await request('GET', adminPath, tokens.admin), 200);
  assert.equal(reread.version, 4);
  assert.deepEqual(reread.warrantyApprovals.map(a => a.optionIndex), [0,1]);
  const merchantCopy = expectStatus(await request('GET', merchantPath, tokens.merchant), 200);
  assert.equal(Object.hasOwn(merchantCopy, 'warrantyApprovals'), false);
  assert.ok(!JSON.stringify(merchantCopy).includes(body.agreementRef));
  assert.equal(expectStatus(await post(adminPath + '/decision', {expectedVersion: 4, expectedRevision: 1,
    decision: 'approve', reason: ''}, tokens.admin, 'warranty-publish-blocked'), 409).code, 'CATALOG_POLICY_NOT_CONFIGURED');
  assert.deepEqual(expectStatus(await request('GET', '/v1/catalog/handsets', tokens.customer), 200), {items: [], publicationEnabled: false});

  // An identical retry from an old admin session must recheck authority after waiting.
  await db.query('begin');
  let queued;
  try {
    await db.query('select id from catalog.submission where id=$1 for update', [draft.id]);
    queued = approve(body, sameKey);
    await waitBlocked(credentials.admin.user);
    expectStatus(await post('/v1/auth/logout-all', {}, tokens.admin), 200);
  } finally {
    await db.query('rollback');
  }
  expectStatus(await queued, 401);
  await login('admin');
  assert.equal(expectStatus(await request('GET', adminPath, tokens.admin), 200).version, 4);

  const changes = expectStatus(await post(adminPath + '/decision', {expectedVersion: 4, expectedRevision: 1,
    decision: 'request_changes', reason: 'توضيح خيار الضمان الثالث'}, tokens.admin, 'warranty-changes'), 200);
  const legacyEdit = expectStatus(await request('PATCH', merchantPath, tokens.merchant,
    {...data, expectedVersion: changes.version, model: 'Legacy editor changed model'}, 'warranty-legacy-edit'), 200);
  assert.deepEqual(legacyEdit.content.warrantyOptions, draft.content.warrantyOptions);
  const currentReview = expectStatus(await request('GET', adminPath, tokens.admin), 200);
  assert.deepEqual(currentReview.warrantyApprovals, []);
  const clear = expectStatus(await request('PATCH', merchantPath, tokens.merchant,
    {...data, expectedVersion: legacyEdit.version, warrantyOptions: []}, 'warranty-explicit-clear'), 200);
  assert.deepEqual(clear.content.warrantyOptions, []);
  const historic = expectStatus(await request('GET', merchantPath + '/revisions/1', tokens.merchant), 200);
  assert.deepEqual(historic.revision.content.warrantyOptions, draft.content.warrantyOptions);
  const diff = expectStatus(await request('GET', merchantPath + '/compare?from=2&to=3', tokens.merchant), 200);
  assert.deepEqual(diff.changes.find(change => change.field === 'warrantyOptions').after, []);
  return {optionsOnOneDraft: true, incompleteApprovalRejected: true, privateAgreement: true, concurrentReview: true,
    idempotentReplay: true, revokedReplayRejected: true, legacyWritePreserved: true, immutablePreviousRevision: true};
};

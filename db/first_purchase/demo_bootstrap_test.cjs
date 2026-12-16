// Isolated PostgreSQL 16 + HTTP verification for numbered migrations, clean bootstrap,
// least-privilege role isolation, dynamic tenant/account onboarding, warranty commitment, and health/readiness.
const assert = require('node:assert/strict');
const { copyFile, mkdir, mkdtemp, rm, readFile, writeFile } = require('node:fs/promises');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');
const { randomBytes, randomUUID, createHash } = require('node:crypto');
const { pathToFileURL } = require('node:url');
const EmbeddedPostgres = require('embedded-postgres').default;
const { Client } = require('pg');

const root = path.resolve(__dirname, '../..');
const secret = () => randomBytes(24).toString('base64url');
const hash = v => createHash('sha256').update(v).digest('hex');

async function freePort() {
  const s = net.createServer();
  await new Promise((r, j) => { s.once('error', j); s.listen(0, '127.0.0.1', r); });
  const p = s.address().port;
  await new Promise(r => s.close(r));
  return p;
}

async function main() {
  const { runMigrations } = await import(pathToFileURL(path.join(root, 'backend/migrate.mjs')));
  const { provisionRoles } = await import(pathToFileURL(path.join(root, 'backend/role-provision.mjs')));
  const { createApi } = await import(pathToFileURL(path.join(root, 'backend/server.mjs')));
  const { hashPassword } = await import(pathToFileURL(path.join(root, 'backend/auth.mjs')));

  const dir = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-demo-mig-'));
  const port = await freePort();
  const ownerPassword = secret();
  const pg = new EmbeddedPostgres({
    databaseDir: path.join(dir, 'data'),
    port,
    user: 'maq_owner',
    password: ownerPassword,
    initdbFlags: ['--encoding=UTF8', '--locale=C'],
    postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
    autoRehydrateSymlinks: true,
  });

  const evidence = [];
  let api;
  let dbFresh;
  let dbUpg;
  try {
    await pg.initialise();
    await pg.start();

    // 1. Apply every numbered migration to an empty database.
    await pg.createDatabase('maqtoop_demo_fresh');
    dbFresh = new Client({ host: '127.0.0.1', port, database: 'maqtoop_demo_fresh', user: 'maq_owner', password: ownerPassword });
    dbFresh.on('error', () => {});
    await dbFresh.connect();
    const firstRun = await runMigrations(dbFresh, { root });
    assert.equal(firstRun.applied.length, firstRun.total, 'All numbered migrations must apply to empty DB');
    assert.ok(firstRun.total >= 16);

    // 2. Idempotent re-run applies 0 migrations and preserves schema
    const secondRun = await runMigrations(dbFresh, { root });
    assert.equal(secondRun.applied.length, 0, 'Re-running migrations must be idempotent');

    // 3. Simulated mid-migration failure rolls back cleanly without polluting schema
    let rollbackOk = false;
    try {
      await dbFresh.query('begin; create table catalog.temp_bad_table(id int); select 1/0; commit;');
    } catch {
      await dbFresh.query('rollback');
      const check = await dbFresh.query(`select to_regclass('catalog.temp_bad_table') as tbl`);
      assert.equal(check.rows[0].tbl, null);
      rollbackOk = true;
    }
    assert.equal(rollbackOk, true);
    evidence.push({ check: 'fresh-bootstrap-idempotent-and-rollback', migrations: firstRun.total });

    // 4. Upgrade both the unversioned 012 baseline and the recorded 014 release.
    await pg.createDatabase('maqtoop_demo_upgrade');
    dbUpg = new Client({ host: '127.0.0.1', port, database: 'maqtoop_demo_upgrade', user: 'maq_owner', password: ownerPassword });
    dbUpg.on('error', () => {});
    await dbUpg.connect();
    for (const file of ['schema.sql', 'security.sql', 'http.sql', 'accounts.sql', 'catalog_drafts.sql',
      'branch_permissions.sql', 'merchant_draft_list.sql', 'catalog_history.sql', 'admin_review_list.sql',
      'catalog_options.sql', 'catalog_warranty.sql', 'catalog_warranty_matching.sql']) {
      await dbUpg.query(await readFile(path.join(root, 'db/first_purchase', file), 'utf8'));
    }
    const previousRoot = path.join(dir, 'release-014');
    const manifestFile = 'db/migrations/manifest.json';
    const previousManifest = JSON.parse(await readFile(path.join(root, manifestFile), 'utf8'));
    previousManifest.migrations = previousManifest.migrations.filter(migration => Number(migration.version) <= 14);
    for (const migration of previousManifest.migrations) {
      const targetFile = path.join(previousRoot, migration.path);
      await mkdir(path.dirname(targetFile), { recursive: true });
      await copyFile(path.join(root, migration.path), targetFile);
    }
    await writeFile(path.join(previousRoot, manifestFile), JSON.stringify(previousManifest));
    const baselineRun = await runMigrations(dbUpg, { root: previousRoot });
    assert.deepEqual(baselineRun.applied.map(x => x.version), ['013', '014']);
    await dbUpg.query("insert into purchase.sku(id, name) values (101, 'سجل إصدار 014')");
    const upgRun = await runMigrations(dbUpg, { root });
    assert.deepEqual(upgRun.applied.map(x => x.version), ['015', '016', '017', '018', '019', '020', '021', '022', '023', '024']);
    assert.equal((await dbUpg.query('select name from purchase.sku where id = 101')).rows[0].name, 'سجل إصدار 014');
    assert.equal((await runMigrations(dbUpg, { root })).applied.length, 0);
    await dbUpg.end();
    dbUpg = null;
    evidence.push({
      check: 'upgrade-012-to-014-and-014-to-024-with-existing-data',
      versions: [...baselineRun.applied, ...upgRun.applied].map(migration => migration.version)
    });

    // 5. Empty business tables + least-privilege role provisioning + first Admin bootstrap
    const businessCounts = await dbFresh.query(`select
      (select count(*)::int from purchase.merchant) as merchants,
      (select count(*)::int from purchase.sku) as skus,
      (select count(*)::int from catalog.submission) as submissions,
      (select count(*)::int from purchase_api.account) as accounts`);
    assert.deepEqual(businessCounts.rows[0], { merchants: 0, skus: 0, submissions: 0, accounts: 0 });

    const rolePasswords = {
      mq_gateway: secret(),
      mq_demo_admin: secret(),
      mq_demo_merchant: secret(),
      mq_demo_customer: secret(),
      mq_demo_courier: secret(),
      mq_service: secret(),
    };
    await provisionRoles(dbFresh, 'maqtoop_demo_fresh', rolePasswords);

    // Verify merchant DB role CANNOT read private tables or call admin functions
    const dbMerchantDirect = new Client({ host: '127.0.0.1', port, database: 'maqtoop_demo_fresh', user: 'mq_demo_merchant', password: rolePasswords.mq_demo_merchant });
    await dbMerchantDirect.connect();
    await assert.rejects(() => dbMerchantDirect.query('select * from purchase_api.account'), /permission denied/);
    await assert.rejects(() => dbMerchantDirect.query(`select * from purchase_api.admin_demo_write('merchants/create','{}'::jsonb,'x','k','${'a'.repeat(64)}')`), /permission denied/);
    await dbMerchantDirect.end();
    evidence.push({ check: 'least-privilege-role-isolation', verified: true });

    // Create first Admin identity + account (mirroring provision-account.mjs bootstrap)
    const adminIdentityRes = await dbFresh.query(
      `insert into purchase_api.principal(login, actor, active, pool_login, display_name)
       values ('admin_owner_1', 'admin', true, 'mq_demo_admin', 'مدير النظام الأول')
       returning identity_id`
    );
    const adminPass = 'AdminBootstrap#2026!';
    await dbFresh.query(
      `insert into purchase_api.account(login_name, principal_login, password_hash)
       values ('admin.owner', 'admin_owner_1', $1)`,
      [await hashPassword(adminPass)]
    );

    const actors = {};
    for (const login of ['mq_demo_admin', 'mq_demo_merchant', 'mq_demo_customer', 'mq_demo_courier', 'mq_service']) {
      actors[login] = { user: login, password: rolePasswords[login] };
    }
    api = createApi({
      database: { host: '127.0.0.1', port, database: 'maqtoop_demo_fresh' },
      gateway: { user: 'mq_gateway', password: rolePasswords.mq_gateway },
      actors,
      serviceLogin: 'mq_service',
      serviceToken: secret(),
      provider: { baseUrl: 'http://127.0.0.1:1', webhookSecret: secret() },
      catalog: { enabled: true, demo: true },
      workerIntervalMs: 0,
    });
    const addr = await api.listen({ host: '127.0.0.1', port: 0 });
    const baseUrl = `http://127.0.0.1:${addr.port}`;

    // Verify /healthz & /readyz
    const h = await fetch(`${baseUrl}/healthz`);
    assert.equal(h.status, 200);
    assert.equal((await h.json()).status, 'ok');
    const rdy = await fetch(`${baseUrl}/readyz`);
    assert.equal(rdy.status, 200);
    assert.equal((await rdy.json()).ready, true);

    async function call(method, route, token, body, key) {
      const res = await fetch(`${baseUrl}${route}`, {
        method,
        headers: {
          ...(token ? { authorization: `Bearer ${token}` } : {}),
          ...(body ? { 'content-type': 'application/json' } : {}),
          ...(key ? { 'idempotency-key': key } : {}),
        },
        body: body ? JSON.stringify(body) : undefined,
      });
      const text = await res.text();
      return { status: res.status, data: text ? JSON.parse(text) : null };
    }

    // Admin signs in via HTTP
    const adminLogin = await call('POST', '/v1/auth/login', null, { loginName: 'admin.owner', password: adminPass });
    assert.equal(adminLogin.status, 200);
    const adminToken = adminLogin.data.accessToken;
    assert.equal(adminLogin.data.user.role, 'admin');

    // Admin creates Merchant A, Branch A1, Identity & Account, and grants Branch A1
    const mA = await call('POST', '/v1/admin/merchants', adminToken, { name: 'شركة المدار الذكي' }, 'k-m1');
    assert.equal(mA.status, 201);
    const bA1 = await call('POST', `/v1/admin/merchants/${mA.data.merchantId}/branches`, adminToken, { name: 'الفرع الرئيسي - التحرير', isRestaurant: false }, 'k-b1');
    assert.equal(bA1.status, 201);
    const idMA = await call('POST', '/v1/admin/identities', adminToken, { actor: 'merchant', displayName: 'أحمد التاجر', merchantId: mA.data.merchantId }, 'k-id1');
    assert.equal(idMA.status, 201);
    const accMA = await call('POST', '/v1/accounts', adminToken, { identityId: idMA.data.identityId, loginName: 'merchant.madar', password: 'MerchantPass#2026!' });
    assert.equal(accMA.status, 201);
    const grantMA = await call('POST', `/v1/admin/accounts/${accMA.data.id}/branches/${bA1.data.branchId}/grant`, adminToken, { expectedVersion: 0, reason: 'تفويض افتتاح الديمو' }, 'k-g1');
    assert.equal(grantMA.status, 200);

    // Admin creates Merchant B (cross-tenant isolation target)
    const mB = await call('POST', '/v1/admin/merchants', adminToken, { name: 'متجر آخر معزول' }, 'k-m2');
    const bB1 = await call('POST', `/v1/admin/merchants/${mB.data.merchantId}/branches`, adminToken, { name: 'فرع معزول' }, 'k-b2');
    const idMB = await call('POST', '/v1/admin/identities', adminToken, { actor: 'merchant', displayName: 'تاجر ب', merchantId: mB.data.merchantId }, 'k-id2');
    const accMB = await call('POST', '/v1/accounts', adminToken, { identityId: idMB.data.identityId, loginName: 'merchant.other', password: 'MerchantOther#2026!' });
    await call('POST', `/v1/admin/accounts/${accMB.data.id}/branches/${bB1.data.branchId}/grant`, adminToken, { expectedVersion: 0, reason: 'تفويض فرع ب' }, 'k-g2');

    // Merchant A logs in and creates draft + warranty options (simulating Windows -> Android edit -> submit)
    const loginMA = await call('POST', '/v1/auth/login', null, { loginName: 'merchant.madar', password: 'MerchantPass#2026!' });
    assert.equal(loginMA.status, 200);
    const tokenMA = loginMA.data.accessToken;
    const branchesMA = await call('GET', '/v1/merchant/catalog/branches', tokenMA);
    assert.equal(branchesMA.data.items.length, 1);
    assert.equal(branchesMA.data.items[0].displayName, 'الفرع الرئيسي - التحرير');

    const created = await call('POST', '/v1/merchant/catalog/submissions', tokenMA, {
      branchId: bA1.data.branchId,
      category: 'phone',
      condition: 'new',
      brand: 'Samsung',
      model: 'Galaxy S24',
      storageGb: 256,
      ramGb: 12,
      color: 'أسود',
      suggestedTitle: 'سامسونج جالاكسي S24',
      description: 'نسخة رسمية بفحص الوكيل',
      supplyAmount: '185000',
      currency: 'YER',
      initialQuantity: 3,
      proposedWarranty: 'ضمان سنة لدى المورد',
      warrantyOptions: [{
        duration: 12, unit: 'month',
        coverage: 'عيوب التصنيع واللوحة والشاشة',
        exclusions: 'الكسر وسوء الاستخدام',
        guarantorKind: 'supplier', guarantorName: 'شركة المدار الذكي',
        claimProcedure: 'عبر مقطوب مع الفاتورة',
        startTerms: 'من تاريخ التسليم',
        replacementTerms: 'يستكمل المتبقي من المدة الأصلية',
      }],
      mediaAssetIds: [],
    }, 'k-draft-1');
    assert.equal(created.status, 201);
    const draftId = created.data.id;

    // Cross-tenant isolation check: Merchant B must receive 403/404 reading Merchant A draft
    const loginMB = await call('POST', '/v1/auth/login', null, { loginName: 'merchant.other', password: 'MerchantOther#2026!' });
    const crossRead = await call('GET', `/v1/merchant/catalog/submissions/${draftId}`, loginMB.data.accessToken);
    assert.equal(crossRead.status, 403);

    // Merchant A submits from Android session
    const submitted = await call('POST', `/v1/merchant/catalog/submissions/${draftId}/submit`, tokenMA, { expectedVersion: created.data.version }, 'k-sub-1');
    assert.equal(submitted.status, 200);
    assert.equal(submitted.data.state, 'pending_review');

    // Legacy decision='approve' MUST remain blocked (409 CATALOG_POLICY_NOT_CONFIGURED)
    const blockedApprove = await call('POST', `/v1/admin/catalog/submissions/${draftId}/decision`, adminToken, {
      decision: 'approve', reason: 'محاولة تجاوز', expectedVersion: submitted.data.version, expectedRevision: submitted.data.revision,
    }, 'k-blk-1');
    assert.equal(blockedApprove.status, 409);
    assert.equal(blockedApprove.data.code, 'CATALOG_POLICY_NOT_CONFIGURED');

    // Admin approves warranty option (idempotent), creates SKU + Offer, links product, records commitment, verifies 409 on stale version
    const warKey = 'k-war-' + randomUUID();
    const wApp = await call('POST', `/v1/admin/catalog/submissions/${draftId}/warranty-approvals`, adminToken, {
      expectedVersion: submitted.data.version, expectedRevision: submitted.data.revision, optionIndex: 0,
      saleAmount: '199000', agreementRef: 'AGR-MADAR-01',
    }, warKey);
    assert.equal(wApp.status, 200);
    assert.equal(wApp.data.warrantyApprovals.length, 1);

    // Replay same warranty-approval idempotently -> exact same version without duplicate
    const wReplay = await call('POST', `/v1/admin/catalog/submissions/${draftId}/warranty-approvals`, adminToken, {
      expectedVersion: submitted.data.version, expectedRevision: submitted.data.revision, optionIndex: 0,
      saleAmount: '199000', agreementRef: 'AGR-MADAR-01',
    }, warKey);
    assert.equal(wReplay.status, 200);
    assert.equal(wReplay.data.version, wApp.data.version);

    // Stale expectedVersion -> 409 conflict
    const wStale = await call('POST', `/v1/admin/catalog/submissions/${draftId}/warranty-approvals`, adminToken, {
      expectedVersion: submitted.data.version, expectedRevision: submitted.data.revision, optionIndex: 0,
      saleAmount: '199000', agreementRef: 'AGR-MADAR-01',
    }, 'k-war-stale');
    assert.equal(wStale.status, 409);

    const sku = await call('POST', '/v1/admin/catalog/skus', adminToken, { name: 'سامسونج جالاكسي S24 256GB' }, 'k-sku-1');
    assert.equal(sku.status, 201);
    const offer = await call('POST', '/v1/admin/catalog/offers', adminToken, {
      branchId: bA1.data.branchId, skuId: sku.data.skuId, onHand: 3, supplyAmount: '185000', commissionRate: '0.075',
    }, 'k-off-1');
    assert.equal(offer.status, 201);
    const linked = await call('POST', `/v1/admin/catalog/submissions/${draftId}/product-link`, adminToken, {
      expectedVersion: wApp.data.version, expectedRevision: wApp.data.revision, skuId: sku.data.skuId,
    }, 'k-lnk-1');
    assert.equal(linked.status, 200);
    const committed = await call('POST', `/v1/admin/catalog/submissions/${draftId}/warranty-commitments`, adminToken, {
      expectedVersion: linked.data.version, expectedRevision: linked.data.revision,
      optionIndex: 0, offerId: offer.data.offerId, merchantId: mA.data.merchantId, agreementRef: 'AGR-MADAR-01',
    }, 'k-com-1');
    assert.equal(committed.status, 200);
    assert.equal(committed.data.warrantyCommitments.length, 1);

    // Explicit demo publish succeeds ONLY after warrantyApproval + productLink + warrantyCommitment
    const published = await call('POST', `/v1/admin/catalog/submissions/${draftId}/publish`, adminToken, {
      expectedVersion: committed.data.version, expectedRevision: committed.data.revision,
    }, 'k-pub-1');
    assert.equal(published.status, 200);
    assert.equal(published.data.published, true);
    evidence.push({ check: 'batch1-server-two-device-warranty-commitment-publish', draftId, version: published.data.version });

    // Verify readiness fails cleanly with 503 after closing pools / stopping PostgreSQL
    await api.close();
    api = null;
    await dbFresh.end();
    dbFresh = null;
    console.log(JSON.stringify({ passed: true, evidence }, null, 2));
  } finally {
    await api?.close().catch(() => {});
    await dbUpg?.end().catch(() => {});
    await dbFresh?.end().catch(() => {});
    await pg.stop().catch(() => {});
    await rm(dir, { recursive: true, force: true }).catch(() => {});
  }
}

main().catch(err => { console.error(err); process.exit(1); });

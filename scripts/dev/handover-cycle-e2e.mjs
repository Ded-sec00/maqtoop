import { createHash, randomBytes } from 'node:crypto';
import { execFileSync, spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../..');
const requirePg = createRequire(path.join(root, 'db/first_purchase/package.json'));
const EmbeddedPostgres = requirePg('embedded-postgres').default;
const { Client } = requirePg('pg');

const { runMigrations } = await import(pathToFileURL(path.join(root, 'backend/migrate.mjs')).href);
const { provisionRoles } = await import(pathToFileURL(path.join(root, 'backend/role-provision.mjs')).href);
const { hashPassword } = await import(pathToFileURL(path.join(root, 'backend/auth.mjs')).href);
const { createApi } = await import(pathToFileURL(path.join(root, 'backend/server.mjs')).href);

const secret = () => randomBytes(24).toString('base64url');
const sha256 = v => createHash('sha256').update(v).digest('hex');

async function freePort() {
  const s = net.createServer();
  await new Promise((r, j) => { s.once('error', j); s.listen(0, '127.0.0.1', r); });
  const p = s.address().port;
  await new Promise(r => s.close(r));
  return p;
}

const outEvidence = process.env.MAQTOOP_HANDOVER_EVIDENCE
  ? path.resolve(process.env.MAQTOOP_HANDOVER_EVIDENCE)
  : path.join('E:\\مقطوب\\output', 'handover-review-2026-12-09');
mkdirSync(outEvidence, { recursive: true });
const workDir = mkdtempSync(path.join(os.tmpdir(), 'maqtoop-handover-pg-'));
const pgPort = await freePort();
const apiPort = await freePort();
const ownerPass = secret();

const roles = {
  mq_gateway: secret(),
  mq_demo_admin: secret(),
  mq_demo_merchant: secret(),
  mq_demo_customer: secret(),
  mq_demo_courier: secret(),
  mq_service: secret(),
};

const adminLogin = 'admin_handover';
const adminPassword = secret();
const merchantLogin = 'merchant_handover';
const merchantPassword = secret();
const otherLogin = 'other_handover';
const otherPassword = secret();
const pngPath = path.join(workDir, 'product-handover.png');
const statePath = path.join(workDir, 'handover-state.json');
const cfgPath = path.join(workDir, 'handover-config.json');

// Generate crisp 480x360 PNG test product graphic via Python PIL/zlib
execFileSync('python', ['-c', `
import zlib, struct, pathlib
w, h = 480, 360
rows = []
for y in range(h):
    row = bytearray([0])
    for x in range(w):
        if x < 8 or x >= w-8 or y < 8 or y >= h-8:
            row.extend((230, 0, 34, 255))
        elif 110 <= x <= 370 and 60 <= y <= 300:
            if (x - 240)**2 + (y - 180)**2 <= 70**2:
                row.extend((21, 25, 35, 255))
            else:
                row.extend((242, 244, 248, 255))
        else:
            row.extend((255, 255, 255, 255))
    rows.append(bytes(row))
raw = b''.join(rows)
def chunk(tag, data):
    return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)
png = b'\\x89PNG\\r\\n\\x1a\\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw, 6)) + chunk(b'IEND', b'')
pathlib.Path(r'${pngPath}').write_bytes(png)
`], { stdio: 'inherit' });

const pg = new EmbeddedPostgres({
  databaseDir: path.join(workDir, 'data'),
  port: pgPort,
  user: 'maq_owner',
  password: ownerPass,
  initdbFlags: ['--encoding=UTF8', '--locale=C'],
  postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
  autoRehydrateSymlinks: true,
});

const dotnetExe = path.join('C:\\tmp\\maqtoop-dotnet', 'dotnet.exe');
const testDll = path.join(root, 'apps/desktop/Maqtoop.Desktop.Tests/bin/Release/net10.0-windows/Maqtoop.Desktop.Tests.dll');

function runDotnetAsync(args, env) {
  return new Promise((resolve, reject) => {
    const child = spawn(dotnetExe, args, { env, stdio: ['ignore', 'pipe', 'pipe'] });
    let stdout = '', stderr = '';
    child.stdout.on('data', d => { stdout += d.toString(); });
    child.stderr.on('data', d => { stderr += d.toString(); });
    child.on('error', reject);
    child.on('close', code => {
      if (code === 0) resolve(stdout);
      else reject(new Error(`dotnet exited ${code}: stdout=${stdout} stderr=${stderr}`));
    });
  });
}

let api;
try {
  await pg.initialise();
  await pg.start();
  await pg.createDatabase('maqtoop_handover');

  const ownerDb = new Client({ host: '127.0.0.1', port: pgPort, database: 'maqtoop_handover', user: 'maq_owner', password: ownerPass });
  await ownerDb.connect();
  const mig = await runMigrations(ownerDb, { root });
  await provisionRoles(ownerDb, 'maqtoop_handover', roles);

  // Verify empty business state before bootstrap admin
  const preCounts = await ownerDb.query(`select
    (select count(*)::int from purchase.merchant) as merchants,
    (select count(*)::int from purchase.branch) as branches,
    (select count(*)::int from catalog.submission) as submissions,
    (select count(*)::int from purchase_api.account) as accounts`);
  if (Object.values(preCounts.rows[0]).some(v => v !== 0)) {
    throw new Error('Clean DB must start empty: ' + JSON.stringify(preCounts.rows[0]));
  }

  // Bootstrap first admin account (matching provision-account.mjs & demo_bootstrap_test.cjs)
  await ownerDb.query(
    `insert into purchase_api.principal(login, actor, active, pool_login, display_name)
     values ('admin_handover_principal', 'admin', true, 'mq_demo_admin', 'مدير التشغيل التجريبي')`
  );
  await ownerDb.query(
    `insert into purchase_api.account(login_name, principal_login, password_hash)
     values ($1, 'admin_handover_principal', $2)`,
    [adminLogin, await hashPassword(adminPassword)]
  );
  await ownerDb.end();

  const makeApi = async () => {
    const svcToken = secret();
    const db2 = new Client({ host: '127.0.0.1', port: pgPort, database: 'maqtoop_handover', user: 'maq_owner', password: ownerPass });
    await db2.connect();
    await db2.query(
      `insert into purchase_api.http_session(token_hash, login, expires_at)
       values ($1, 'mq_service', clock_timestamp() + interval '7 days')
       on conflict (token_hash) do update set expires_at = excluded.expires_at, revoked = false`,
      [sha256(svcToken)]
    );
    await db2.end();
    const srv = createApi({
      database: { host: '127.0.0.1', port: pgPort, database: 'maqtoop_handover' },
      gateway: { user: 'mq_gateway', password: roles.mq_gateway },
      serviceLogin: 'mq_service',
      serviceToken: svcToken,
      provider: { baseUrl: 'https://sandbox-disabled.invalid', webhookSecret: secret() },
      catalog: { enabled: true, demo: true },
      workerIntervalMs: 0,
      actors: {
        mq_demo_admin: { user: 'mq_demo_admin', password: roles.mq_demo_admin },
        mq_demo_merchant: { user: 'mq_demo_merchant', password: roles.mq_demo_merchant },
        mq_demo_customer: { user: 'mq_demo_customer', password: roles.mq_demo_customer },
        mq_demo_courier: { user: 'mq_demo_courier', password: roles.mq_demo_courier },
        mq_service: { user: 'mq_service', password: roles.mq_service },
      },
    });
    await srv.listen({ host: '127.0.0.1', port: apiPort });
    return srv;
  };

  writeFileSync(cfgPath, JSON.stringify({
    apiUrl: `http://127.0.0.1:${apiPort}`,
    adminLogin,
    adminPassword,
    merchantLogin,
    merchantPassword,
    otherLogin,
    otherPassword,
    pngPath,
    captureDir: outEvidence,
    statePath,
  }));

  api = await makeApi();
  console.log('[Handover E2E] Phase 1 starting on clean empty PostgreSQL 16 (migrations:', mig.total, ')...');
  const p1Raw = await runDotnetAsync([testDll, '--handover-phase1'], {
    ...process.env, MAQTOOP_HANDOVER_CONFIG: cfgPath,
  });
  const p1 = JSON.parse(p1Raw.trim());
  if (p1.failed !== 0 || p1.skipped !== 0) {
    throw new Error('Phase 1 failed: ' + JSON.stringify(p1));
  }
  console.log('[Handover E2E] Phase 1 passed:', p1.count, 'tests.');

  console.log('[Handover E2E] Stopping HTTP API + PostgreSQL 16 for restart durability verification...');
  await api.close();
  api = null;
  await pg.stop();

  console.log('[Handover E2E] Restarting PostgreSQL 16 + HTTP API on the same data directory...');
  await pg.start();
  api = await makeApi();

  const p2Raw = await runDotnetAsync([testDll, '--handover-phase2'], {
    ...process.env, MAQTOOP_HANDOVER_CONFIG: cfgPath,
  });
  const p2 = JSON.parse(p2Raw.trim());
  if (p2.failed !== 0 || p2.skipped !== 0) {
    throw new Error('Phase 2 failed: ' + JSON.stringify(p2));
  }
  const persisted = JSON.parse(readFileSync(statePath, 'utf8'));
  const summary = {
    ok: true,
    migrationsApplied: mig.total,
    preBootstrapEmptyCounts: preCounts.rows[0],
    phase1: p1,
    phase2: p2,
    persistedDraftId: persisted.draftId,
    persistedAssetId: persisted.assetId,
    persistedImageSha256: persisted.imageSha256,
    persistedVersion: persisted.expectedVersion,
    persistedRevision: persisted.expectedRevision,
    persistedTitle: persisted.expectedTitle,
    skuId: persisted.skuId,
    offerId: persisted.offerId,
    evidenceDir: outEvidence,
  };
  writeFileSync(path.join(outEvidence, 'handover-cycle-report.json'), JSON.stringify(summary, null, 2));
  console.log(JSON.stringify(summary, null, 2));
} finally {
  if (api) { try { await api.close(); } catch {} }
  try { await pg.stop(); } catch {}
  rmSync(workDir, { recursive: true, force: true });
}

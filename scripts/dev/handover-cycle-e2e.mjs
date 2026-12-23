import { createHash, randomBytes } from 'node:crypto';
import { execFile, spawn } from 'node:child_process';
import { existsSync, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { promisify } from 'node:util';

if (process.platform !== 'win32') throw new Error('The WPF handover test requires Windows.');
const root = fileURLToPath(new URL('../../', import.meta.url));
const requirePg = createRequire(path.join(root, 'db/first_purchase/package.json'));
const EmbeddedPostgres = requirePg('embedded-postgres').default;
const { Client } = requirePg('pg');
const requireBackend = createRequire(path.join(root, 'backend/package.json'));
const sharp = requireBackend('sharp');
const { pg_ctl } = await import(pathToFileURL(requirePg.resolve('@embedded-postgres/windows-x64')));
const execFileAsync = promisify(execFile);

const localDotnet = path.join(root, '.tools', 'dotnet', 'dotnet.exe');
const dotnetExe = process.env.MAQTOOP_DOTNET || (existsSync(localDotnet) ? localDotnet : 'dotnet');
const testDll = path.join(root, 'apps/desktop/Maqtoop.Desktop.Tests/bin/Release/net10.0-windows/Maqtoop.Desktop.Tests.dll');
if (!existsSync(testDll)) throw new Error('Build apps/desktop/Maqtoop.Desktop.slnx in Release before running handover.');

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
  : mkdtempSync(path.join(os.tmpdir(), 'maqtoop-handover-evidence-'));
if (process.env.MAQTOOP_HANDOVER_EVIDENCE) mkdirSync(outEvidence, { recursive: true });
const workPrefix = path.join(path.resolve(os.tmpdir()), 'maqtoop-handover-pg-');
const workDir = mkdtempSync(workPrefix);
const dataDir = path.join(workDir, 'data');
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

const pg = new EmbeddedPostgres({
  databaseDir: dataDir,
  port: pgPort,
  user: 'maq_owner',
  password: ownerPass,
  initdbFlags: ['--encoding=UTF8', '--locale=C'],
  postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
  autoRehydrateSymlinks: true,
});

async function stopPostgres() {
  if (!existsSync(path.join(dataDir, 'postmaster.pid'))) return;
  await execFileAsync(pg_ctl, ['stop', '-D', dataDir, '-m', 'fast', '-w', '-t', '15'], {
    windowsHide: true, timeout: 20000,
  });
  if (existsSync(path.join(dataDir, 'postmaster.pid'))) throw new Error('Test PostgreSQL did not shut down.');
}

function runDotnetAsync(args, env) {
  return new Promise((resolve, reject) => {
    const child = spawn(dotnetExe, args, { env, stdio: ['ignore', 'pipe', 'pipe'], timeout: 240000 });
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

async function runPhase(mode, expectedCount) {
  const output = await runDotnetAsync([testDll, mode], { ...process.env, MAQTOOP_HANDOVER_CONFIG: cfgPath });
  const report = JSON.parse(output.trim());
  const ids = new Set(report.tests?.map(test => test.id));
  if (report.completed !== true || report.failed !== 0 || report.skipped !== 0 ||
      report.configuration !== 'Release' || report.count !== expectedCount ||
      report.tests?.length !== expectedCount || ids.size !== expectedCount ||
      report.tests.some(test => !test.id || test.passed !== true || test.category !== 'http')) {
    throw new Error(`${mode} did not produce ${expectedCount} passing handover cases.`);
  }
  return report;
}

let api;
let ownerDb;
try {
  await sharp(fileURLToPath(new URL('../../apps/desktop/Maqtoop.Merchant/Assets/Mascot.jpg', import.meta.url))).png().toFile(pngPath);
  await sharp(fileURLToPath(new URL('../../apps/desktop/Maqtoop.Admin/Assets/Mascot.jpg', import.meta.url))).jpeg().toFile(pngPath + ' صورة ثانية.jpg');
  await pg.initialise();
  await pg.start();
  await pg.createDatabase('maqtoop_handover');

  ownerDb = new Client({ host: '127.0.0.1', port: pgPort, database: 'maqtoop_handover', user: 'maq_owner', password: ownerPass });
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
  ownerDb = null;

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
  const p1 = await runPhase('--handover-phase1', 5);
  console.log('[Handover E2E] Phase 1 passed:', p1.count, 'tests.');

  console.log('[Handover E2E] Stopping HTTP API + PostgreSQL 16 for restart durability verification...');
  await api.close();
  api = null;
  await stopPostgres();

  console.log('[Handover E2E] Restarting PostgreSQL 16 + HTTP API on the same data directory...');
  await pg.start();
  api = await makeApi();

  const p2 = await runPhase('--handover-phase2', 2);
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
  try {
    await ownerDb?.end();
    await api?.close();
  } finally {
    await stopPostgres();
    const cleanupPath = path.resolve(workDir);
    if (!cleanupPath.startsWith(workPrefix) || path.dirname(cleanupPath) !== path.dirname(workPrefix)) {
      throw new Error('Unexpected handover test directory.');
    }
    rmSync(cleanupPath, { recursive: true, force: true });
  }
}

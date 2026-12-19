// Verify an installed (or staged) runtime using an isolated disposable database.
import assert from 'node:assert/strict';
import { verifyPosting } from './verify-admin-posting.mjs';
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { mkdtemp, mkdir, readFile, unlink, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const [runtimeArgument, evidenceArgument] = process.argv.slice(2);
if (process.platform !== 'win32' || !runtimeArgument || !evidenceArgument)
  throw new Error('Pass the installed Windows runtime directory and a private evidence directory.');
const root = fileURLToPath(new URL('../../', import.meta.url));
const runtime = path.resolve(runtimeArgument);
const evidence = path.resolve(evidenceArgument);
const node = path.join(runtime, 'node.exe');
const launcher = path.join(runtime, 'backend/local-demo.mjs');
const isX86 = process.arch === 'ia32';
const dotnet = process.env.MAQTOOP_DEMO_VERIFY_DOTNET || path.join(root, isX86 ? '.tools/dotnet-x86/dotnet.exe' : '.tools/dotnet/dotnet.exe');
const testDll = path.join(root, 'apps/desktop/Maqtoop.Desktop.Tests/bin/Release/net10.0-windows/Maqtoop.Desktop.Tests.dll');
const { Client } = createRequire(launcher)('pg');
const sharp = createRequire(launcher)('sharp');
const privateRoot = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-local-demo-verify-'));
await mkdir(evidence, { recursive: true });
const configPath = path.join(privateRoot, 'test-config.json');
const env = { ...process.env, MAQTOOP_LOCAL_DEMO_HOME: path.join(privateRoot, 'data'), MAQTOOP_HANDOVER_CONFIG: configPath };
delete env.NODE_OPTIONS;
delete env.NODE_PATH;
const randomPassword = () => randomBytes(24).toString('base64url');
const settings = {
  runtimeDirectory: runtime, apiUrl: isX86 ? 'http://127.0.0.1:43653' : 'http://127.0.0.1:43651',
  adminLogin: 'local-admin-test', adminPassword: randomPassword(),
  merchantLogin: 'local-merchant-test', merchantPassword: randomPassword(),
  otherLogin: 'local-other-test', otherPassword: randomPassword(),
  captureDir: evidence, statePath: path.join(privateRoot, 'draft.json'), pngPath: path.join(privateRoot, 'draft.png'),
};

function run(file, args, input, timeout = 20000) {
  return new Promise((resolve, reject) => {
    const child = spawn(file, args, { env, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'], timeout });
    let stdout = '', stderr = '';
    child.stdout.on('data', d => { stdout += d.toString(); });
    child.stderr.on('data', d => { stderr += d.toString(); });
    child.stdin.on('error', () => {});
    child.once('error', reject);
    child.once('close', code => resolve({ code, stdout, stderr }));
    child.stdin.end(input);
  });
}

const cli = (command, input, timeout) => run(node, [launcher, command], input, timeout);
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
let server;
let serverExit;
async function startServer() {
  server = spawn(node, [launcher, 'start'], { env, windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'] });
  let startup = '';
  server.stdout.on('data', d => { startup += d.toString(); });
  serverExit = new Promise((resolve, reject) => {
    server.on('error', reject);
    server.on('exit', resolve);
  });
  const deadline = Date.now() + 90000;
  do {
    const result = await cli('status');
    if (result.code === 0) return JSON.parse(result.stdout);
    if (server.exitCode !== null) throw new Error(`Local runtime stopped before ready: ${startup.trim()}`);
    await sleep(350);
  } while (Date.now() < deadline);
  throw new Error('Local runtime startup timed out.');
}

async function stopServer() {
  if (!server || server.exitCode !== null) return;
  const result = await cli('stop', undefined, 35000);
  if (result.code !== 0) throw new Error('Local runtime did not stop cleanly.');
  const exit = await Promise.race([serverExit, sleep(4500).then(() => -1)]);
  assert.equal(exit, 0);
}

async function nativeCases(mode, expected) {
  const result = await run(dotnet, [testDll, mode], undefined, 240000);
  const report = JSON.parse(result.stdout.trim());
  if (result.code !== 0 || report.failed || report.skipped || report.count !== expected ||
      report.configuration !== 'Release' || !report.tests.every(item => item.passed)) {
    throw new Error(`${mode}: ${JSON.stringify(report.tests.filter(item => !item.passed))}\n${result.stderr}`);
  }
  return report.count;
}

async function cleanCounts(posting = false) {
  const config = JSON.parse(await readFile(path.join(env.MAQTOOP_LOCAL_DEMO_HOME, 'local-runtime.json'), 'utf8'));
  const owner = new Client({ host: '127.0.0.1', port: config.port, database: 'maqtoop_local_demo',
    user: 'maqtoop_local_owner', password: config.ownerPassword });
  try {
    await owner.connect();
    if (posting) return await verifyPosting(owner,settings);
    const counts = (await owner.query(`select
      (select count(*)::int from purchase_api.account) accounts,
      (select count(*)::int from purchase.merchant) merchants,
      (select count(*)::int from purchase.branch) branches,
      (select count(*)::int from purchase.sku) products,
      (select count(*)::int from purchase.stock) stock,
      (select count(*)::int from purchase.purchase_order) orders,
      (select count(*)::int from catalog.media_asset) images,
      (select count(*)::int from catalog.submission) drafts`)).rows[0];
    assert.ok(Object.values(counts).every(value => value === 0));
    const migrations = (await owner.query('select count(*)::int from purchase_api.schema_migration')).rows[0].count;
    assert.ok(migrations > 0);
    return { counts, migrations };
  } finally {
    await owner.end();
  }
}

try {
  await sharp({ create: { width: 480, height: 360, channels: 3, background: '#e60022' } }).png().toFile(settings.pngPath);
  await writeFile(configPath, JSON.stringify(settings), { mode: 0o600 });
  assert.deepEqual(await startServer(), { needsAdmin: true });
  const { counts, migrations } = await cleanCounts();
  const wizard = await nativeCases('--local-demo-bootstrap', 1);
  assert.deepEqual(JSON.parse((await cli('status')).stdout), { needsAdmin: false });
  const duplicate = await cli('bootstrap', JSON.stringify({ loginName: 'duplicate-test', password: randomPassword() }));
  assert.equal(duplicate.code, 1);
  assert.deepEqual(JSON.parse(duplicate.stdout), { code: 'ALREADY_INITIALIZED' });
  const publish = await fetch(`${settings.apiUrl}/v1/admin/catalog/submissions/00000000-0000-0000-0000-000000000000/publish`, { method: 'POST' });
  const pos = await fetch(`${settings.apiUrl}/v1/merchant/pos`, { method: 'POST' });
  assert.equal(publish.status, 401);
  assert.equal(pos.status, 401);
  const disallowed = await fetch(`${settings.apiUrl}/v1/gift-cards`, { method: 'POST' });
  assert.equal(disallowed.status, 403);
  const phase1 = await nativeCases('--handover-phase1', 5);
  await stopServer();
  assert.deepEqual(await startServer(), { needsAdmin: false });
  const phase2 = await nativeCases('--handover-phase2', 2);
  const posting = await cleanCounts(true);
  await stopServer();
  assert.equal((await cli('stop')).code, 0);
  const result = { ok: true, architecture: process.arch, counts, migrations, wizard, phase1, phase2, posting, duplicateAdminRejected: true, unauthenticatedPublicationAndPosRejected: true, unrelatedMutationBlocked: true };
  await writeFile(path.join(evidence, 'verification.json'), JSON.stringify(result, null, 2));
  console.log(JSON.stringify(result));
} finally {
  try { await stopServer(); } finally { await unlink(configPath).catch(() => {}); }
}

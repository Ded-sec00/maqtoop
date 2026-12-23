// Verify an installed (or staged) runtime using an isolated disposable database.
import assert from 'node:assert/strict';
import { verifyPosting } from './verify-admin-posting.mjs';
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { cp, copyFile, mkdtemp, mkdir, readFile, unlink, writeFile } from 'node:fs/promises';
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
const previous = process.argv.find(arg=>arg.startsWith('--upgrade-from='))?.slice('--upgrade-from='.length);
const restoreCheck = process.argv.includes('--restore-check');
if(previous) assert.notEqual(path.resolve(previous).toLowerCase(), runtime.toLowerCase());
let node = path.join(previous || runtime, 'node.exe');
let launcher = path.join(previous || runtime, 'backend/local-demo.mjs');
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
// Run the UI probes against the files installed by Inno without modifying the installation.
const installed = process.argv.includes('--installed-suite');
let harness;
async function prepareProbe(runtime, label) {
  harness = path.join(privateRoot, label);
  const suite = path.resolve(runtime, '../..');
  assert.equal(path.basename(path.dirname(runtime)).toLowerCase(), 'admin');
  await mkdir(harness);
  for (const ext of ['exe','dll','deps.json','runtimeconfig.json']) {
    const name = 'Maqtoop.Desktop.Tests.' + ext;
    await copyFile(path.join(path.dirname(testDll), name), path.join(harness, name));
  }
  for (const [role, assembly] of [['Admin','Admin'],['Merchant','Merchant'],['Host','LocalHost'],
    ['Admin','Desktop.Core'],['Admin','Desktop.UI']]) {
    const name = 'Maqtoop.' + assembly + '.dll';
    await copyFile(path.join(suite, role, name), path.join(harness, name));
  }
  for (const role of ['Admin','Merchant','Host'])
    await cp(path.join(suite,role,'assets'), path.join(harness,'assets'), { recursive:true });
  env.DOTNET_ROOT = path.join(suite,'Admin','dotnet');
  env[isX86 ? 'DOTNET_ROOT_X86' : 'DOTNET_ROOT_X64'] = env.DOTNET_ROOT;
}
if (installed) await prepareProbe(previous || runtime, 'probe');
const randomPassword = () => randomBytes(24).toString('base64url');
const settings = {
  installedSuite: installed, runtimeDirectory: previous || runtime, apiUrl: isX86 ? 'http://127.0.0.1:43653' : 'http://127.0.0.1:43651',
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
    child.once('close', (code, signal) => resolve({ code, signal, stdout, stderr }));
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
  const result = installed
    ? await run(path.join(harness,'Maqtoop.Desktop.Tests.exe'), [mode], undefined, 240000)
    : await run(dotnet, [testDll, mode], undefined, 240000);
  if (!result.stdout.trim()) throw new Error(`${mode}: no test report, exit=${result.code}, signal=${result.signal}, stderr bytes=${Buffer.byteLength(result.stderr)}`);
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
    if (posting) {
      const saved = JSON.parse(await readFile(settings.statePath, 'utf8'));
      const contact=(await owner.query(`
        select c.phone,c.city,c.agreement_status, b.city as branch_city
          from catalog.submission s join catalog.merchant_contact c on c.merchant_id=s.merchant_id
          join catalog.branch_profile b on b.branch_id=s.branch_id where s.id=$1`,[saved.draftId])).rows;
      assert.deepEqual(contact,[{phone:'777123456',city:'تعز',agreement_status:'pending',branch_city:'Sanaa'}]);
      const images = (await owner.query(`
        select m.id::text, m.content_type, encode(sha256(m.content),'hex') as hash,
          m.checksum = encode(sha256(m.content),'hex') as intact
        from catalog.submission s
        join catalog.submission_revision r on r.submission_id=s.id and r.revision_number=s.current_revision
        cross join lateral jsonb_array_elements_text(r.content->'mediaAssetIds') with ordinality as x(id,pos)
        join catalog.media_asset m on m.id::text=x.id and m.branch_id=s.branch_id and m.merchant_id=s.merchant_id
        where s.id=$1 order by x.pos`,[saved.draftId])).rows;
      assert.deepEqual(images,[
        {id:saved.assetId,content_type:'image/png',hash:saved.imageSha256.toLowerCase(),intact:true},
        {id:saved.secondAsset,content_type:'image/jpeg',hash:saved.secondSha.toLowerCase(),intact:true}
      ]);
      assert.equal((await owner.query('select count(*)::int as n from catalog.media_asset')).rows[0].n,2);
      const events=(await owner.query(`
        select e.action,e.delta,e.balance,e.branch::text as branch
          from catalog.stock_event e join catalog.purchase_batch b on b.id=e.batch
         where b.invoice_ref=$1 order by e.id`, ['QA-LOT-01'])).rows;
      assert.deepEqual(events.map(e=>[e.action,e.delta,e.balance]),[
        ['purchase',8,8],['send',-3,5],['receive',3,3],['approve',-1,2]
      ]);
      assert.equal(events[0].branch,events[1].branch);
      assert.equal(events[2].branch,events[3].branch);
      assert.notEqual(events[0].branch,events[2].branch);
      const balances=(await owner.query(`
        select s.branch::text as branch,s.units
          from catalog.stock_balance s join catalog.purchase_batch b on b.id=s.batch
         where b.invoice_ref=$1 order by s.units desc`,['QA-LOT-01'])).rows;
      assert.deepEqual(balances,[{branch:events[0].branch,units:5},{branch:events[2].branch,units:2}]);
      const shifts=(await owner.query(`
        select opening::int,expected::int,counted::int,closed is not null as closed,
          coalesce(length(btrim(note)),0)>0 as explained
        from catalog.cash_shift where branch=$1 order by opened`,[events[2].branch])).rows;
      assert.deepEqual(shifts.map(s=>[s.opening,s.expected,s.counted,s.closed,s.explained]),[
        [1000,1000,1000,true,false],[1000,1000,900,true,true],[1000,1000,1100,true,true]
      ]);
      return {...await verifyPosting(owner,settings),merchantContactVerified:true,imageBytesAndOrderVerified:true,lotMovementVerified:true,shiftCountsVerified:true};
    }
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
  await sharp(fileURLToPath(new URL('../../apps/desktop/Maqtoop.Merchant/Assets/Mascot.jpg', import.meta.url))).png().toFile(settings.pngPath);
  await sharp(fileURLToPath(new URL('../../apps/desktop/Maqtoop.Admin/Assets/Mascot.jpg', import.meta.url))).jpeg().toFile(settings.pngPath + ' صورة ثانية.jpg');
  await writeFile(configPath, JSON.stringify(settings), { mode: 0o600 });
  assert.deepEqual(await startServer(), { needsAdmin: true });
  let { counts, migrations } = await cleanCounts();
  const initialMigrations = migrations;
  const wizard = await nativeCases('--local-demo-bootstrap', 1);
  assert.deepEqual(JSON.parse((await cli('status')).stdout), { needsAdmin: false });
  if (previous) {
    assert.ok(installed, 'Provide --installed-suite for upgrade verification');
    await stopServer();
    node=path.join(runtime,'node.exe');
    launcher=path.join(runtime,'backend/local-demo.mjs');
    settings.runtimeDirectory=runtime;
    await prepareProbe(runtime,'updated-probe');
    await writeFile(configPath, JSON.stringify(settings), {mode:0o600});
    assert.deepEqual(await startServer(), {needsAdmin:false});
    const cfg=JSON.parse(await readFile(path.join(env.MAQTOOP_LOCAL_DEMO_HOME,'local-runtime.json'),'utf8'));
    const owner=new Client({host:'127.0.0.1',port:cfg.port,database:'maqtoop_local_demo',user:'maqtoop_local_owner',password:cfg.ownerPassword});
    try {
      await owner.connect();
      const result=await owner.query('select (select count(*)::int from purchase_api.schema_migration) migrations, (select count(*)::int from purchase_api.account) accounts');
      assert.equal(result.rows[0].accounts,1);
      migrations=result.rows[0].migrations;
      assert.equal(migrations,JSON.parse(await readFile(path.join(runtime,'db/migrations/manifest.json'),'utf8')).migrations.length);
      assert.ok(migrations >= initialMigrations);
    } finally { await owner.end(); }
  }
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
  if (restoreCheck) {
    // Only copy the stopped, disposable test cluster. Never point at a user's data home.
    const backup=path.join(privateRoot,'backup');
    const restored=path.join(privateRoot,'restored');
    assert.equal(env.MAQTOOP_LOCAL_DEMO_HOME,path.join(privateRoot,'data'));
    await cp(env.MAQTOOP_LOCAL_DEMO_HOME,backup,{recursive:true,force:false,errorOnExist:true});
    await cp(backup,restored,{recursive:true,force:false,errorOnExist:true});
    env.MAQTOOP_LOCAL_DEMO_HOME=restored;
  }
  assert.deepEqual(await startServer(), { needsAdmin: false });
  const phase2 = await nativeCases('--handover-phase2', 2);
  const posting = await cleanCounts(true);
  if (process.argv.includes('--posting-ui')) {
    posting.uiCases=await nativeCases('--admin-posting-ui',11);
    const config=JSON.parse(await readFile(path.join(env.MAQTOOP_LOCAL_DEMO_HOME,'local-runtime.json'),'utf8'));
    const owner=new Client({host:'127.0.0.1',port:config.port,database:'maqtoop_local_demo',
      user:'maqtoop_local_owner',password:config.ownerPassword});
    try {
      await owner.connect();
      const receipts=(await owner.query('select screen from admin_ops.receipt order by id')).rows;
      assert.equal(receipts.length,27);
      assert.deepEqual(receipts.slice(16).map(x=>x.screen).sort(),[...posting.screens].sort());
      const balances=(await owner.query('select account,sum(debit)::int as net from admin_ops.entry group by account')).rows;
      assert.deepEqual(Object.fromEntries(balances.map(x=>[x.account,x.net])),
        {INV:1190,DIFF:110,CASH:650,AP:-950,EQ:-1200,BANK:100,UIBANK:100});
      const stock=(await owner.query('select warehouse,quantity from admin_ops.balance order by warehouse')).rows;
      assert.deepEqual(stock.map(x=>[x.warehouse,x.quantity]),[['U1',6],['U2',3],['WH1',7],['WH2',4]]);
      posting.uiBalancesVerified=true;
    } finally { await owner.end(); }
  }
  await stopServer();
  assert.equal((await cli('stop')).code, 0);
  const hostCycle = installed && process.argv.includes('--host-cycle')
    ? await nativeCases('--installed-host-cycle',5) : 0;
  const result = { ok: true, hostCycle, installed, upgrade: Boolean(previous), initialMigrations, restoreCheck, architecture: process.arch, counts, migrations, wizard, phase1, phase2, posting, duplicateAdminRejected: true, unauthenticatedPublicationAndPosRejected: true, unrelatedMutationBlocked: true };
  await writeFile(path.join(evidence, 'verification.json'), JSON.stringify(result, null, 2));
  console.log(JSON.stringify(result));
} finally {
  try { await stopServer(); } finally { await unlink(configPath).catch(() => {}); }
}

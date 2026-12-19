// Local synthetic fixture only. Never accepts a database URL or production configuration.
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { mkdtemp, readFile, writeFile, mkdir } from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import net from 'node:net';
import http from 'node:http';
import { randomBytes, createHash, randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const requireFixture = createRequire(path.join(root, 'db/first_purchase/package.json'));
const { default: EmbeddedPostgres } = await import(pathToFileURL(requireFixture.resolve('embedded-postgres')));
const { Client } = requireFixture('pg');
const { createApi } = await import(pathToFileURL(path.join(root, 'backend/server.mjs')));
const { hashPassword } = await import(pathToFileURL(path.join(root, 'backend/auth.mjs')));
const sharp = createRequire(path.join(root, 'backend/package.json'))('sharp');
const secret = () => randomBytes(32).toString('base64url');
const hash = value => createHash('sha256').update(value).digest('hex');
const args = process.argv.slice(2);
if (args.length && (args.length !== 2 || args[0] !== '--runtime-file' || !path.isAbsolute(args[1]))) {
  throw new Error('Usage: node scripts/dev/admin-sandbox.mjs [--runtime-file ABSOLUTE_PRIVATE_PATH]');
}
const privateDir = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-admin-sandbox-'));
const runtimeFile = args[1] || path.join(privateDir, 'runtime.json');
const relative = path.relative(root, runtimeFile);
if (!relative.startsWith('..' + path.sep) && !path.isAbsolute(relative)) throw new Error('Runtime secrets must be outside the repository');
const portProbe = net.createServer();
await new Promise((resolve, reject) => { portProbe.once('error', reject); portProbe.listen(0, '127.0.0.1', resolve); });
const port = portProbe.address().port;
await new Promise(resolve => portProbe.close(resolve));
const database = 'maqtoop_test_admin';
const ownerPassword = secret();
const logs = [];
const postgres = new EmbeddedPostgres({ databaseDir: path.join(privateDir, 'data'), port,
  user: 'maq_fixture_owner', password: ownerPassword,
  initdbFlags: ['--encoding=UTF8', '--locale=C'], postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
  autoRehydrateSymlinks: true, onLog: message => logs.push(String(message)), onError: message => logs.push(String(message)) });
let db, locker, api, controller, closing = false, databaseStarted = false;
const credentials = {}, accounts = {}, tokens = {};
async function close() {
  if (closing) return; closing = true;
  if (controller) await new Promise(resolve => { controller.close(resolve); controller.closeAllConnections(); });
  await locker?.end().catch(() => {});
  await api?.close().catch(() => {});
  await db?.end().catch(() => {});
  if (process.platform==='win32' && databaseStarted) {
    // embedded-postgres.stop() uses taskkill /f on Windows. pg_ctl instead
    // waits for PostgreSQL to flush and remove postmaster.pid normally.
    const {pg_ctl}=await import(pathToFileURL(requireFixture.resolve('@embedded-postgres/windows-x64')));
    const stopped=spawnSync(pg_ctl,['stop','-D',path.join(privateDir,'data'),'-m','fast','-w','-t','15'],{windowsHide:true,encoding:'utf8',timeout:20000});
    if(stopped.status!==0){await writeFile(path.join(privateDir,'shutdown-failure.txt'),stopped.stderr||stopped.error?.message||'pg_ctl failed').catch(()=>{});throw new Error('Synthetic PostgreSQL shutdown failed');}
  } else await postgres.stop().catch(() => {});
}
process.once('SIGINT', () => { close().then(() => process.exit()); });
process.once('SIGTERM', () => { close().then(() => process.exit()); });
try {
  await postgres.initialise();
  await postgres.start();
  databaseStarted = true;
  await postgres.createDatabase(database);
  db = new Client({ host: '127.0.0.1', port, database, user: 'maq_fixture_owner', password: ownerPassword });
  await db.connect();
  locker = new Client({ host: '127.0.0.1', port, database, user: 'maq_fixture_owner', password: ownerPassword });
  await locker.connect();
  for (const file of ['schema.sql', 'security.sql', 'http.sql', 'accounts.sql', 'catalog_drafts.sql',
    'branch_permissions.sql', 'merchant_draft_list.sql', 'catalog_history.sql', 'admin_review_list.sql', 'catalog_options.sql',
    'catalog_warranty.sql', 'catalog_warranty_matching.sql']) {
    await db.query(await readFile(path.join(root, 'db/first_purchase', file), 'utf8'));
  }
  // Direct SQL is solely synthetic setup, matching the existing PostgreSQL/HTTP fixture baseline.
  await db.query(`insert into purchase.merchant values(1,'Synthetic Merchant A'),(2,'Synthetic Merchant B');
    insert into purchase.branch values(1,1),(2,1),(3,2);
    insert into purchase.sku values(1,'Existing synthetic handset');
    insert into purchase.stock(id,branch_id,sku_id,on_hand) values(1,1,1,1);
    insert into purchase.offer values(1,1,54000,0.1);
    insert into purchase_api.eligible_offer values(1)`);
  async function snapshot() {
    const result = {};
    for (const table of ['sku','stock','offer','quote','hold','payment','purchase_order','order_item','payable','journal','posting']) {
      result[table] = (await db.query('select * from purchase.' + table + ' order by 1')).rows;
    }
    result.eligible = (await db.query('select * from purchase_api.eligible_offer order by 1')).rows;
    return JSON.stringify(result);
  }
  const baseline = await snapshot();
  const prefix = 'admin_fixture_' + randomBytes(5).toString('hex');
  for (const [label, actor, merchantId, customerId] of [
    ['gateway',null,null,null], ['admin','admin',null,null], ['admin2','admin',null,null], ['merchant','merchant',1,null],
    ['other','merchant',2,null], ['customer','customer',null,1], ['service','service',null,null]]) {
    const login = prefix + '_' + label, password = secret();
    credentials[label] = { user: login, password };
    await db.query(`create role "${login}" login password '${password}' nosuperuser nocreatedb nocreaterole noinherit nobypassrls`);
    await db.query(`grant connect on database "${database}" to "${login}"; grant usage on schema purchase_api to "${login}"`);
    if (!actor) {
      for (const fn of ['authenticate(text)','auth_lookup(text,text)','auth_failure(text)','auth_login(uuid,integer,text,text)']) {
        await db.query(`grant execute on function purchase_api.${fn} to "${login}"`);
      }
      continue;
    }
    await db.query('insert into purchase_api.principal(login,actor,merchant_id,customer_id) values($1,$2,$3,$4)', [login,actor,merchantId,customerId]);
    for (const fn of ['account_read(text,jsonb,text)','account_write(text,jsonb,text)','account_credentials(text)',
      'catalog_read(text,jsonb,text)','catalog_write(text,jsonb,text,text,text,bytea)','branch_access_read(text,jsonb,text)',
      'branch_access_write(text,jsonb,text,text,text)','merchant_catalog_list(jsonb,text)','catalog_history(text,jsonb,text)',
      'catalog_review_list(jsonb,text)','catalog_options(text,jsonb,text)']) {
      await db.query(`grant execute on function purchase_api.${fn} to "${login}"`);
    }
    if (actor !== 'service') {
      if (actor === 'admin') await db.query(`grant execute on function purchase_api.approve_catalog_warranty(jsonb,text,text,text) to "${login}"`);
      accounts[label] = { loginName: label + '.sandbox', password: secret() };
      await db.query('insert into purchase_api.account(login_name,principal_login,password_hash) values($1,$2,$3)',
        [accounts[label].loginName,login,await hashPassword(accounts[label].password)]);
    }
  }
  await db.query('insert into purchase_api.principal_branch(login,branch_id) values($1,1),($1,2),($2,3)',
    [credentials.merchant.user,credentials.other.user]);
  const serviceToken = secret();
  await db.query("insert into purchase_api.http_session(token_hash,login,expires_at) values($1,$2,clock_timestamp()+interval '1 hour')",
    [hash(serviceToken),credentials.service.user]);
  let drop = null;
  const testHooks = {
    beforeCommit: async c => { if (drop && drop.key === c.key && drop.phase === 'before') { drop=null;c.response.destroy(); } },
    afterCommit: async c => { if (drop && drop.key === c.key && drop.phase === 'after') { drop=null;c.response.destroy(); } },
  };
  api = createApi({ database: { host:'127.0.0.1',port,database }, gateway:credentials.gateway,
    actors:Object.fromEntries(Object.values(credentials).map(c => [c.user,c])), serviceLogin:credentials.service.user,serviceToken,
    provider:{ baseUrl:'http://127.0.0.1:1',webhookSecret:secret() }, workerIntervalMs:0,catalog:{enabled:true},audit:()=>{},testHooks });
  await api.listen({host:'127.0.0.1',port:0});
  const mutationRequests = {};
  let interruptAdminRead = false;
  api.server.prependListener('request', req => {
    if (interruptAdminRead && req.method==='GET' && req.url.split('?')[0]==='/v1/admin/catalog/merchants') {
      req.socket.destroy();
      return;
    }
    if (['POST','PATCH'].includes(req.method) && req.url?.startsWith('/v1/merchant/catalog/')) {
      const operation = req.url.endsWith('/submit') ? 'submit' : req.url.endsWith('/withdraw') ? 'withdraw'
        : req.url==='/v1/merchant/catalog/media' ? 'upload' : req.url==='/v1/merchant/catalog/submissions' ? 'create' : 'update';
      mutationRequests[operation]=(mutationRequests[operation]||0)+1;
    }
  });
  const apiUrl = 'http://127.0.0.1:' + api.server.address().port;
  async function request(method, route, token, body, extra = {}) {
    const response = await fetch(apiUrl + route, { method, headers: { 'content-type':'application/json',
      ...(token ? {authorization:'Bearer ' + token} : {}), ...(method==='POST' ? {'idempotency-key':randomUUID()} : {}), ...extra },
      ...(body === undefined ? {} : {body:Buffer.isBuffer(body) ? body : JSON.stringify(body)}) });
    return { status:response.status, body:response.headers.get('content-type')?.startsWith('image/')
      ? Buffer.from(await response.arrayBuffer()) : await response.json() };
  }
  async function login(label) {
    const response = await request('POST','/v1/auth/login',null,accounts[label]);
    assert.equal(response.status,200, 'Fixture login failed for ' + label);
    tokens[label] = response.body.accessToken;
    return tokens[label];
  }
  for (const label of Object.keys(accounts)) await login(label);
  const merchantAccountId = (await db.query('select id::text from purchase_api.account where principal_login=$1', [credentials.merchant.user])).rows[0].id;
  const png = await sharp({create:{width:160,height:160,channels:3,background:'#216869'}}).png().toBuffer();
  const pngPath = path.join(privateDir, 'synthetic-editor.png');
  await writeFile(pngPath, png, {mode:0o600});
  const image = await request('POST','/v1/merchant/catalog/media',tokens.merchant,png,
    {'content-type':'image/png','x-catalog-branch-id':'1'});
  assert.equal(image.status,201, 'Synthetic private PNG upload failed');
  const assetId = image.body.assetId, route = '/v1/merchant/catalog/submissions';
  const data = {branchId:'1',category:'phone',condition:'new',brand:'Synthetic',model:'Handset',storageGb:128,ramGb:8,
    color:'black',suggestedTitle:'Synthetic handset',description:'Invented development fixture; no company assets',
    supplyAmount:'54000.25',currency:'YER',initialQuantity:1,proposedWarranty:'',mediaAssetIds:[]};
  const ids = [];
  for (let index=1; index<=26; index++) {
    const response = await request('POST',route,tokens.merchant,{...data,model:'Handset '+index,
      suggestedTitle:'Synthetic handset '+String(index).padStart(2,'0'),mediaAssetIds:index===1?[assetId]:[]});
    assert.equal(response.status,201, 'Synthetic draft creation failed'); ids.push(response.body.id);
  }
  const second = await request('POST',route,tokens.merchant,{...data,branchId:'2',model:'Second branch'});
  const foreign = await request('POST',route,tokens.other,{...data,branchId:'3',model:'Private foreign handset'});
  assert.equal(second.status,201); assert.equal(foreign.status,201);
  const gateDraftId = ids[24];
  const native = await request('PATCH',route+'/'+ids[1],tokens.merchant,
    {...data,model:'NativeReview',suggestedTitle:'Synthetic native review',mediaAssetIds:[assetId],expectedVersion:1},
    {'idempotency-key':randomUUID()});
  assert.equal(native.status,200,'Native review specimen update failed');
  for(const id of ids) assert.equal((await request('POST',route+'/'+id+'/submit',tokens.merchant,{expectedVersion:id===ids[1]?2:1})).status,200);
  assert.equal((await request('POST',route+'/'+foreign.body.id+'/submit',tokens.other,{expectedVersion:1})).status,200);
  async function invariants() {
    await login('admin'); await login('customer');
    const approval = await request('POST','/v1/admin/catalog/submissions/'+gateDraftId+'/decision',tokens.admin,
      {decision:'approve',reason:'',expectedVersion:2,expectedRevision:1});
    const publicList = await request('GET','/v1/catalog/handsets',tokens.customer);
    return {publicationBlocked:approval.status===409 && approval.body.code==='CATALOG_POLICY_NOT_CONFIGURED'
      && publicList.status===200 && publicList.body.items.length===0, stockMoneyUnchanged:baseline===await snapshot(),
      approvalStatus:approval.status,approvalCode:approval.body.code,publicStatus:publicList.status,publicCode:publicList.body.code,publicItems:publicList.body.items?.length};
  }
  const controlToken = secret();
  let locked = false;
  let queue = Promise.resolve();
  controller = http.createServer((req,res) => {
    req.resume();
    const handle = async () => {
      if (req.headers.authorization !== 'Bearer '+controlToken) { res.writeHead(401); res.end(); return; }
      let output;
      const url = new URL(req.url, 'http://127.0.0.1');
      if (req.method==='POST' && req.url==='/shutdown') {
        output={stopping:true};
        // Close API pools before PostgreSQL, avoiding unhandled pool errors
        // and a forced Windows job termination halfway through DB shutdown.
        res.once('finish',()=>{close().then(()=>process.exit(0),()=>process.exit(1));});
      } else if (req.method==='POST' && ['/interrupt-admin-read','/resume-admin-read'].includes(req.url)) {
        interruptAdminRead=req.url==='/interrupt-admin-read';
        output={interrupted:interruptAdminRead};
      } else if (req.method==='GET' && req.url==='/invariants') output=await invariants();
      else if (req.method==='GET' && url.pathname==='/counts') {
        output={};const id=url.searchParams.get('id');assert(!id||/^[a-f0-9-]{36}$/.test(id));
        for(const table of ['review_decision','audit_event','request_result']) {
          const clause=id ? (table==='review_decision' ? ' where submission_id=$1' : " where resource=$1 and operation='review/decision'") : '';
          output[table]=Number((await db.query('select count(*) as total from catalog.'+table+clause,id?[id]:[])).rows[0].total);
        }
        output.stockMoneyUnchanged=baseline===await snapshot();
      } else if (req.method==='POST' && url.pathname==='/lock') {
        assert.equal(locked,false);const id=url.searchParams.get('id');assert(/^[a-f0-9-]{36}$/.test(id));
        await locker.query('begin');await locker.query('select id from catalog.submission where id=$1 for update',[id]);
        locked=true;output={locked:true};
      } else if (req.method==='GET' && url.pathname==='/waiting') {
        output={waiting:Number((await db.query('select count(*) as total from pg_stat_activity where $1 = any(pg_blocking_pids(pid))',[locker.processID])).rows[0].total)};
      } else if (req.method==='POST' && url.pathname==='/unlock') {
        await locker.query('rollback');locked=false;output={unlocked:true};
      } else if (req.method==='POST' && ['/expire-session','/revoke-session'].includes(url.pathname)) {
        const label=url.searchParams.get('actor')||'admin';assert(['admin','admin2'].includes(label));
        await db.query(url.pathname==='/revoke-session' ? "update purchase_api.http_session set revoked=true where login=$1" : "update purchase_api.http_session set expires_at=clock_timestamp()-interval '1 second' where login=$1",[credentials[label].user]);output={invalidated:true};
      } else if (req.method==='POST' && url.pathname==='/drop') {
        const key=url.searchParams.get('key'),phase=url.searchParams.get('phase');assert(/^[A-Za-z0-9:._-]{1,200}$/.test(key));assert(['before','after'].includes(phase));drop={key,phase};output={armed:true};
      } else if (req.method==='POST' && req.url==='/reset') {
        if(locked){await locker.query('rollback');locked=false;}drop=null;await db.query('delete from purchase_api.login_throttle');output={reset:true};
      } else {res.writeHead(404);res.end();return;}
      res.writeHead(200,{'content-type':'application/json','cache-control':'no-store'});res.end(JSON.stringify(output));
    };
    queue=queue.then(handle).catch(()=>{if(!res.headersSent)res.writeHead(500);res.end('{"code":"FIXTURE_CONTROL_FAILED"}');});
  });
  await new Promise((resolve,reject)=>{controller.once('error',reject);controller.listen(0,'127.0.0.1',resolve);});
  const controlUrl='http://127.0.0.1:'+controller.address().port;
  const runtime = {apiUrl,...accounts,merchantAccountId,branchId:'1',secondBranchId:'2',foreignBranchId:'3',
    ownDraftId:ids[0],draftIds:ids,foreignDraftId:foreign.body.id,secondDraftId:second.body.id,assetId,pngPath,controlUrl,controlToken,
    fixtureType:'real PostgreSQL + existing HTTP API; synthetic seed only',privateDirectory:privateDir};
  const checks=await invariants();
  await writeFile(path.join(privateDir,'checks.json'),JSON.stringify(checks,null,2),{mode:0o600});
  assert.equal(checks.publicationBlocked,true);assert.equal(checks.stockMoneyUnchanged,true);

  // Private bootstrap material is stored outside Git, never printed.
  await writeFile(path.join(privateDir,'credentials.json'),JSON.stringify({ownerPassword,credentials,serviceToken}),{mode:0o600});
  await mkdir(path.dirname(runtimeFile),{recursive:true});
  await writeFile(runtimeFile,JSON.stringify(runtime,null,2)+'\n',{mode:0o600,flag:'wx'});
  console.log('READY '+runtimeFile+' '+apiUrl);
} catch(error) {
  await writeFile(path.join(privateDir,'failure.txt'),String(error.stack)+'\n'+logs.join('\n'),{mode:0o600}).catch(()=>{});
  console.error('Admin sandbox failed; private diagnostic: '+path.join(privateDir,'failure.txt'));
  await close(); process.exitCode=1;
}

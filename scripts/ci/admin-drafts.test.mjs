import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createDemoRoutes } from '../../backend/demo-routes.mjs';

const request = (url, flags, method='GET') =>
  createDemoRoutes({ configuredLogins: [], merchantOnly:true, ...flags })(
    {url, method, headers:{}}, {}, {});

test('merchant mode never enables administration drafts', async () => {
  for (const method of ['GET','POST'])
    assert.equal(await request('/v1/admin/drafts/A54',{merchantEnabled:true},method),null);
});

test('draft opt-in does not expose merchant or simulation routes', async () => {
  const flags={draftsEnabled:true,merchantEnabled:false};
  for(const path of ['/v1/merchant/orders','/v1/merchant/inventory/1','/v1/admin/orders'])
    assert.equal(await request(path,flags),null);
  for(const method of ['GET','POST'])
    await assert.rejects(request('/v1/admin/drafts/A54',flags,method), {code:'INVALID_SESSION'});
});

test('database allowlist matches all desktop form fields', async () => {
  const source=await readFile(new URL('../../apps/desktop/Maqtoop.Admin/Workspace/DeskMap.cs',import.meta.url),'utf8');
  const sql=await readFile(new URL('../../db/migrations/025_admin_drafts.sql',import.meta.url),'utf8');
  const desktop=Object.fromEntries([...source.matchAll(/\["(A\d+)"\] = new\("[^"]+", (\[.*?\])\)/g)].map(([,id,fields])=>[id,JSON.parse(fields)]));
  assert.equal(Object.keys(desktop).length,53);
  assert.deepEqual(JSON.parse(sql.split('$fields$')[1]),desktop);
});

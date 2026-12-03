const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {setTimeout: delay} = require('node:timers/promises');
const {Client} = require('pg');

async function main() {
  assert.match(process.env.PGDATABASE || '', /^maqtoop_test_/);
  const db = new Client();
  const other = new Client();
  const reader = new Client();
  const submission = '00000000-0000-4000-8000-000000000001';
  const migration = name => fs.readFileSync(path.join(__dirname, name + '.sql'), 'utf8');
  const candidates = async option => (await db.query(
    'select offer_id, sale_amount::text from catalog.warranty_candidates where submission_id=$1 and revision_number=1 and option_index=$2 order by financial_rank, offer_id',
    [submission, option])).rows;
  await db.connect();
  try {
    for (const file of ['schema','security','http','accounts','catalog_drafts','branch_permissions',
      'merchant_draft_list','catalog_history','admin_review_list','catalog_options','catalog_warranty']) {
      await db.query(migration(file));
    }
    const sql = migration('catalog_warranty_matching');
    await assert.rejects(db.query(sql.replace(/commit;\s*$/i, 'select 1/0; commit;')), {code:'22012'});
    await db.query('rollback');
    assert.equal((await db.query("select to_regclass('catalog.warranty_commitment') as relation")).rows[0].relation, null);
    await db.query(sql);
    assert.deepEqual(await candidates(0), []);
    await db.query(`
      insert into purchase.merchant values (1,'A'),(2,'B');
      insert into purchase.branch values (1,1),(2,2);
      insert into purchase.sku values (1,'Handset'),(2,'Different handset');
      insert into purchase.stock(id,branch_id,sku_id,on_hand) values (1,1,1,1),(2,2,1,1),(3,2,2,1);
      insert into purchase.offer values (1,1,50000,0.1),(2,2,48000,0.1),(3,3,45000,0.1),(4,1,47000,0.1);
      insert into purchase_api.eligible_offer values (1),(2),(3);
      insert into purchase_api.principal(login,actor,merchant_id) values ('reviewer','admin',null),('author','merchant',1);
    `);
    const terms = {duration:1, unit:'year', coverage:'Manufacturing defects', exclusions:'Impact',
      guarantorKind:'manufacturer', guarantorName:'Demo', claimProcedure:'Contact Maqtoop',
      startTerms:'Delivery', replacementTerms:'Per demo agreement'};
    await db.query('begin');
    await db.query("insert into catalog.submission(id,merchant_id,branch_id,created_by,state) values ($1,1,1,'author','pending_review')",[submission]);
    await db.query('insert into catalog.submission_revision(submission_id,revision_number,content) values ($1,1,$2)',[
      submission, {warrantyOptions:[terms,{...terms,duration:6,unit:'month'},{...terms,exclusions:'Impact and battery'}]}
    ]);
    await db.query(`insert into catalog.warranty_approval(submission_id,revision_number,option_index,sale_amount,agreement_ref,reviewer)
      values ($1,1,0,55000.50,'DEMO-YEAR','reviewer'),($1,1,1,54000,'DEMO-HALF','reviewer'),
             ($1,1,2,52000,'DEMO-DIFFERENT-TERMS','reviewer')`, [submission]);
    await db.query('insert into catalog.warranty_product_revision(submission_id,revision_number,sku_id) values ($1,1,1)',[submission]);
    await db.query('commit');

    const commitOffer = (merchant, offer, option, evidence) => db.query(`
      insert into catalog.warranty_commitment(submission_id,revision_number,option_index,offer_id,merchant_id,agreement_ref,reviewer)
      values ($1,1,$2,$3,$4,$5,'reviewer')`,[submission,option,offer,merchant,evidence]);
    await commitOffer(1,1,0,'A-year');
    await commitOffer(2,2,1,'B-half');
    await commitOffer(2,2,2,'B-different-year');
    await commitOffer(1,4,0,'Generally ineligible offer');
    await assert.rejects(commitOffer(2,2,0,'   '),{code:'23514'});
    await assert.rejects(commitOffer(2,2,3,'Unapproved option'),{code:'23503'});
    await assert.rejects(commitOffer(2,3,0,'Wrong SKU'),{code:'23514'});
    await assert.rejects(commitOffer(1,2,0,'Wrong merchant'),{code:'23514'});
    assert.deepEqual(await candidates(0),[{offer_id:'1',sale_amount:'55000.50'}]);
    assert.deepEqual(await candidates(1),[{offer_id:'2',sale_amount:'54000'}]);
    await commitOffer(2,2,0,'B expressly agrees to this year version');
    assert.deepEqual(await candidates(0),[{offer_id:'2',sale_amount:'55000.50'},{offer_id:'1',sale_amount:'55000.50'}]);
    await db.query('begin');
    await db.query('update purchase.offer set supply_yer=50000 where id=2');
    const ranks = async () => (await db.query(`select financial_rank from catalog.warranty_candidates
      where submission_id=$1 and option_index=0 order by offer_id`,[submission])).rows.map(row=>row.financial_rank);
    assert.deepEqual(await ranks(),['1','1']);
    await db.query('update purchase.offer set rate=0.15 where id=2');
    assert.deepEqual(await ranks(),['2','1']);
    await db.query('rollback');
    await db.query('begin');
    await db.query('update purchase.offer set stock_id=1 where id=2');
    assert.deepEqual(await candidates(0),[{offer_id:'1',sale_amount:'55000.50'}]);
    await db.query('rollback');
    await db.query('begin');
    await db.query('create role warranty_preview_reader');
    await db.query('set local role warranty_preview_reader');
    await assert.rejects(candidates(0),{code:'42501'});
    await db.query('rollback');

    // Two independent buyers see the same last physical unit through different options.
    for (const [quote, option] of [[101,0],[102,1]]) {
      const result = await db.query(`insert into purchase.quote(id,customer_id,offer_id,price,supply,fee,expires)
        select $3::bigint,$3::bigint,offer_id,sale_amount,supply_yer,fee,clock_timestamp()+interval '1 hour'
        from catalog.warranty_candidates where submission_id=$1 and option_index=$2 and financial_rank=1`,
        [submission,option,quote]);
      assert.equal(result.rowCount,1);
    }
    await Promise.all([other.connect(),reader.connect()]);
    await db.query('begin');
    assert.equal((await db.query('select purchase.reserve(101) as held')).rows[0].held,true);
    const rival = other.query('select purchase.reserve(102) as held');
    try {
      const deadline = Date.now() + 5000;
      while (!(await reader.query('select $1::integer=any(pg_blocking_pids($2::integer)) as waiting',
        [db.processID,other.processID])).rows[0].waiting) {
        assert.ok(Date.now() < deadline,'second reservation never waited on first');
        await delay(15);
      }
    } finally {
      await db.query('commit');
      assert.equal((await rival).rows[0].held,false);
    }
    assert.deepEqual((await db.query('select on_hand,held,allocated from purchase.stock where id=2')).rows[0],
      {on_hand:1,held:1,allocated:0});
    assert.deepEqual(await candidates(1),[]);
    assert.deepEqual(await candidates(0),[{offer_id:'1',sale_amount:'55000.50'}]);
    await db.query('begin');
    await db.query('insert into catalog.submission_revision(submission_id,revision_number,content) values ($1,2,$2)',
      [submission,{warrantyOptions:[terms]}]);
    await db.query('update catalog.submission set current_revision=2 where id=$1',[submission]);
    assert.deepEqual(await candidates(0),[]);
    await db.query('rollback');
    await db.query("update catalog.submission set state='changes_requested' where id=$1",[submission]);
    assert.deepEqual(await candidates(0),[]);
    assert.equal((await db.query('select exists(select from purchase.payment) or exists(select from purchase.journal) as charged')).rows[0].charged,false);
    console.log(JSON.stringify({privateWarrantyMatching:true, exactTerms:true, fixedSalePrice:'55000.50',
      blockedRival:true, oneSharedHold:true, noPayment:true}));
  } finally {
    await Promise.allSettled([db.end(),other.end(),reader.end()]);
  }
}
main().catch(error=>{console.error(error);process.exitCode=1;});

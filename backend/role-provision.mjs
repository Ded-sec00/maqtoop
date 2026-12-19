// Least-privilege PostgreSQL role & demo-pool provisioning helper (operator role only).
export async function provisionRoles(db, database, passwords, { localDemo = false } = {}) {
  const specs = [
    ['mq_gateway', null, ['authenticate(text)', 'auth_lookup(text,text)', 'auth_failure(text)', 'auth_login(uuid,integer,text,text)']],
    ['mq_demo_admin', 'admin', [
      'account_read(text,jsonb,text)', 'account_write(text,jsonb,text)', 'account_credentials(text)',
      'catalog_read(text,jsonb,text)', 'catalog_write(text,jsonb,text,text,text,bytea)',
      'catalog_options(text,jsonb,text)', 'catalog_history(text,jsonb,text)',
      'catalog_review_list(jsonb,text)', 'branch_access_read(text,jsonb,text)',
      'branch_access_write(text,jsonb,text,text,text)', 'approve_catalog_warranty(jsonb,text,text,text)',
      'admin_demo_read(text,jsonb,text)', 'admin_demo_write(text,jsonb,text,text,text)',
      'acceptance_write(text,jsonb,text,text,text)',
      'demo_ops_read(text,jsonb,text)', 'demo_ops_write(text,jsonb,text,text,text)',
    ]],
    ['mq_demo_merchant', 'merchant', [
      'account_read(text,jsonb,text)', 'account_write(text,jsonb,text)', 'account_credentials(text)',
      'catalog_read(text,jsonb,text)', 'catalog_write(text,jsonb,text,text,text,bytea)',
      'catalog_options(text,jsonb,text)', 'catalog_history(text,jsonb,text)',
      'merchant_catalog_list(jsonb,text)', 'http_read(text,jsonb,text)',
      'demo_ops_read(text,jsonb,text)', 'demo_ops_write(text,jsonb,text,text,text)',
    ]],
    ['mq_demo_customer', 'customer', [
      'account_read(text,jsonb,text)', 'account_write(text,jsonb,text)', 'account_credentials(text)',
      'catalog_read(text,jsonb,text)', 'http_read(text,jsonb,text)', 'http_execute(text,jsonb,text,text,text)',
      'acceptance_write(text,jsonb,text,text,text)', 'warranty_details(text,uuid[])', 'customer_catalog_read(text,jsonb,text)',
      'demo_ops_read(text,jsonb,text)', 'demo_ops_write(text,jsonb,text,text,text)',
    ]],
    ['mq_demo_courier', 'courier', [
      'account_read(text,jsonb,text)', 'account_write(text,jsonb,text)', 'account_credentials(text)',
      'http_read(text,jsonb,text)', 'http_execute(text,jsonb,text,text,text)',
      'demo_ops_read(text,jsonb,text)', 'demo_ops_write(text,jsonb,text,text,text)',
    ]],
    ['mq_service', 'service', [
      'http_execute(text,jsonb,text,text,text)', 'next_http_job(text)',
      'finish_http_job(uuid,text)', 'record_http_status(uuid,text,text)',
    ]],
  ];

  if (localDemo) {
    specs.find(([login]) => login === 'mq_demo_admin')[2].push(
      'local_pos_read(text,text)', 'local_demo_provider_event(text,uuid,text)', 'local_demo_remit(bigint,text,text)'
    );
    specs.find(([login]) => login === 'mq_demo_merchant')[2].push(
      'local_pos_read(text,text)', 'local_pos_sell(jsonb,text,text,text)'
    );
  }
  if ((await db.query("select to_regprocedure('purchase_api.merchant_notices(text,boolean,text)') as notices")).rows[0].notices) {
    specs.find(([login]) => login === 'mq_demo_merchant')[2].push(
      'merchant_notices(text,boolean,text)', 'mark_merchant_notices(text,text)'
    );
  }
  if ((await db.query("select to_regprocedure('purchase_api.admin_execute(text,jsonb,text,text)') as ops")).rows[0].ops)
    specs.find(([login]) => login === 'mq_demo_admin')[2].push('admin_execute(text,jsonb,text,text)');
  if ((await db.query("select to_regprocedure('purchase_api.admin_draft(text,jsonb,text,text)') as draft")).rows[0].draft)
    specs.find(([login]) => login === 'mq_demo_admin')[2].push('admin_draft(text,jsonb,text,text)');
  if ((await db.query("select to_regprocedure('purchase_api.admin_ops_read(text,jsonb,text)') as ops")).rows[0].ops)
    specs.find(([login]) => login === 'mq_demo_admin')[2].push('admin_ops_read(text,jsonb,text)');
  if ((await db.query("select to_regprocedure('purchase_api.admin_ops_write(text,text,jsonb,text,text,text)') as ops")).rows[0].ops)
    specs.find(([login]) => login === 'mq_demo_admin')[2].push('admin_ops_write(text,text,jsonb,text,text,text)');
  if ((await db.query("select to_regprocedure('purchase_api.merchant_operations(bigint,jsonb,text,text)') as ops")).rows[0].ops)
    specs.find(([login]) => login === 'mq_demo_merchant')[2].push('merchant_operations(bigint,jsonb,text,text)', 'register_purchase(bigint,jsonb,text,text)');
  if ((await db.query("select to_regprocedure('purchase_api.inventory(bigint,jsonb,text,text)') as inventory")).rows[0].inventory) {
    specs.find(([login]) => login === 'mq_demo_merchant')[2].push('inventory(bigint,jsonb,text,text)', 'branch_feed(text,text)');
  }
  if ((await db.query("select to_regprocedure('purchase_api.merchant_workspace(text,bigint,jsonb,text)') as workspace")).rows[0].workspace) {
    specs.find(([login]) => login === 'mq_demo_merchant')[2].push('merchant_workspace(text,bigint,jsonb,text)');
  }

  // Placeholder IDs exist strictly so pool rows satisfy principal check constraints;
  // dynamic accounts use their own principal row with pool_login pointing to these pools.
  for (const [login, actor, functions] of specs) {
    const pass = passwords[login];
    if (typeof pass !== 'string' || pass.length < 16) {
      throw new Error(`Password >= 16 chars required for role ${login}`);
    }
    const exists = (await db.query('select 1 from pg_roles where rolname = $1', [login])).rowCount > 0;
    const escapedPass = pass.replace(/'/g, "''");
    if (!exists) {
      await db.query(`create role "${login}" login password '${escapedPass}' nosuperuser nocreatedb nocreaterole noinherit nobypassrls`);
    } else {
      await db.query(`alter role "${login}" with login password '${escapedPass}' nosuperuser nocreatedb nocreaterole noinherit nobypassrls`);
    }
    await db.query(`grant connect on database "${database}" to "${login}"`);
    await db.query(`grant usage on schema purchase_api to "${login}"`);
    for (const fn of functions) {
      await db.query(`grant execute on function purchase_api.${fn} to "${login}"`);
    }
    if (actor) {
      await db.query(
        `insert into purchase_api.principal(login, actor, active, customer_id, merchant_id, display_name, is_pool)
         values ($1, $2, true, null, null, $3, $4)
         on conflict (login) do update set active = true, is_pool = excluded.is_pool`,
        [login, actor, `${actor === 'service' ? 'service' : 'pool'}:${actor}`, actor !== 'service']
      );
    }
  }
}

import test from 'node:test';
import assert from 'node:assert/strict';
import { verifyDesktopReport } from './desktop-report.mjs';
const valid = () => ({ schema: 1, completed: true, count: 55, failed: 0, skipped: 0,
  runtime: '.NET 10.0.15', targetFramework: '.NETCoreApp,Version=v10.0', configuration: 'Release',
  tests: [...Array.from({ length: 28 }, (_, i) => ({ id: `state-${i}`, category: 'state', passed: true })),
    ...Array.from({ length: 25 }, (_, i) => ({ id: `http-${i}`, category: 'http', passed: true })),
    ...Array.from({ length: 2 }, (_, i) => ({ id: `wpf-${i}`, category: 'wpf', passed: true }))],
  evidence: { publicationBlocked: true, stockAndMoneyUnchanged: true, realPostgreSqlHttp: true, merchantWpfRendered: true, adminWpfRendered: true } });
test('accepts complete WPF and real database evidence', () => assert.equal(verifyDesktopReport(valid()), 55));
for (const [name, mutate] of [
  ['zero cases', r => { r.tests = []; r.count = 0; }],
  ['missing completion', r => { r.completed = false; }],
  ['old runtime', r => { r.runtime = '.NET 8.0.28'; }],
  ['missing runtime', r => { delete r.runtime; }],
  ['old target framework', r => { r.targetFramework = '.NETCoreApp,Version=v8.0'; }],
  ['debug build', r => { r.configuration = 'Debug'; }],
  ['failure despite completion', r => { r.tests[0].passed = false; }],
  ['failed count', r => { r.failed = 1; }],
  ['skipped cases', r => { r.skipped = 1; }],
  ['duplicate case', r => { r.tests[1].id = r.tests[0].id; }],
  ['invented count', r => { r.count++; }],
  ['missing HTTP coverage', r => { r.tests[28].category = 'state'; }],
  ['missing native window', r => { r.evidence.adminWpfRendered = false; }],
  ['missing invariant', r => { delete r.evidence.stockAndMoneyUnchanged; }],
  ['unknown category', r => { r.tests[0].category = 'mock'; }],
  ['prototype category', r => { r.tests.push({ id: 'malformed', category: '__proto__', passed: true }); r.count++; }],
]) test(`rejects ${name}`, () => { const r = valid(); mutate(r); assert.throws(() => verifyDesktopReport(r)); });

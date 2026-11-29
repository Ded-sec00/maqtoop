import test from 'node:test';
import assert from 'node:assert/strict';
import { verifyAdminReport } from './admin-report.mjs';

const valid = () => [
  ...Array.from({ length: 41 }, (_, testID) => ({ type: 'testDone', testID, result: 'success', skipped: false, hidden: false })),
  { type: 'done', success: true },
];
test('accepts the full successful admin suite', () => assert.equal(verifyAdminReport(valid()), 41));
test('rejects zero tests', () => assert.throws(() => verifyAdminReport([{ type: 'done', success: true }])));
test('rejects missing completion', () => assert.throws(() => verifyAdminReport(valid().slice(0, -1))));
test('rejects a failed run', () => { const rows = valid(); rows.at(-1).success = false; assert.throws(() => verifyAdminReport(rows)); });
test('rejects a failed test despite successful completion', () => { const rows = valid(); rows[0].result = 'failure'; assert.throws(() => verifyAdminReport(rows)); });
test('rejects a skipped live test', () => { const rows = valid(); rows[0].skipped = true; assert.throws(() => verifyAdminReport(rows)); });
test('rejects duplicate completion IDs', () => { const rows = valid(); rows[1].testID = rows[0].testID; assert.throws(() => verifyAdminReport(rows)); });
test('hidden loader tests do not satisfy the count', () => { const rows = valid(); rows[0].hidden = true; assert.throws(() => verifyAdminReport(rows)); });

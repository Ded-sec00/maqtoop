import test from 'node:test';
import assert from 'node:assert/strict';
import { verifyMerchantReport } from './merchant-report.mjs';

const valid = () => [
  ...Array.from({ length: 61 }, (_, testID) => ({ type: 'testDone', testID, result: 'success', skipped: false, hidden: false })),
  { type: 'done', success: true },
];
test('accepts the full successful merchant suite', () => assert.equal(verifyMerchantReport(valid()), 61));
test('rejects zero tests', () => assert.throws(() => verifyMerchantReport([{ type: 'done', success: true }])));
test('rejects missing completion', () => assert.throws(() => verifyMerchantReport(valid().slice(0, -1))));
test('rejects a failed run', () => { const rows = valid(); rows.at(-1).success = false; assert.throws(() => verifyMerchantReport(rows)); });
test('rejects a failed test despite successful completion', () => { const rows = valid(); rows[0].result = 'failure'; assert.throws(() => verifyMerchantReport(rows)); });
test('rejects a skipped live test', () => { const rows = valid(); rows[0].skipped = true; assert.throws(() => verifyMerchantReport(rows)); });
test('rejects duplicate completion IDs', () => { const rows = valid(); rows[1].testID = rows[0].testID; assert.throws(() => verifyMerchantReport(rows)); });
test('hidden loader tests do not satisfy the count', () => { const rows = valid(); rows[0].hidden = true; assert.throws(() => verifyMerchantReport(rows)); });

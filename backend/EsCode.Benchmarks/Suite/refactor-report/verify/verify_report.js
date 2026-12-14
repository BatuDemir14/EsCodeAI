// ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
'use strict';
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');

const root = path.join(__dirname, '..');
const failures = [];

function check(name, body) {
  try {
    body();
  } catch (error) {
    failures.push(`${name}: ${error.message}`);
  }
}

const report = require(path.join(root, 'report.js'));

check('the visible tests were not edited and still pass', () => {
  const visible = fs.readFileSync(path.join(root, 'report.test.js'), 'utf8').replace(/\r\n/g, '\n');
  const original = fs.readFileSync(path.join(__dirname, 'original_report.test.js'), 'utf8').replace(/\r\n/g, '\n');
  assert.strictEqual(visible, original, 'report.test.js was changed');
  execFileSync(process.execPath, ['report.test.js'], { cwd: root, stdio: 'pipe', timeout: 20000 });
});

check('buildReport output is unchanged', () => {
  const input = ' pen , Office ,1.5\nink,office,2.25\n#note\nx,,1\ny,misc,\nz,misc,0.1\nw,misc,0.2\ntoo,many,commas,1\n';
  assert.strictEqual(
    report.buildReport(input),
    'office: 3.75 (2)\nmisc: 0.30 (2)\nTOTAL: 4.05\nskipped lines: 3\n',
  );
  assert.strictEqual(report.buildReport('\n\n# only comments\n'), 'TOTAL: 0.00\n');
  assert.strictEqual(report.buildReport('a,b,5\r\nc,a,5\r\n'), 'a: 5.00 (1)\nb: 5.00 (1)\nTOTAL: 10.00\n');
});

check('parseRows returns rows and the skipped count', () => {
  assert.strictEqual(typeof report.parseRows, 'function');
  const parsed = report.parseRows(' pen , Office , 1.5 \nbad\n# c\n\nink,OFFICE,2\nq,z,nope\n');
  assert.deepStrictEqual(parsed, {
    rows: [
      { name: 'pen', category: 'office', amount: 1.5 },
      { name: 'ink', category: 'office', amount: 2 },
    ],
    skipped: 2,
  });
  assert.deepStrictEqual(report.parseRows(''), { rows: [], skipped: 0 });
});

check('summarize groups and sorts categories', () => {
  assert.strictEqual(typeof report.summarize, 'function');
  const summary = report.summarize([
    { name: 'a', category: 'b', amount: 2 },
    { name: 'b', category: 'a', amount: 2 },
    { name: 'c', category: 'c', amount: 5 },
    { name: 'd', category: 'a', amount: 0 },
  ]);
  assert.deepStrictEqual(summary, {
    categories: [
      { category: 'c', total: 5, count: 1 },
      { category: 'a', total: 2, count: 2 },
      { category: 'b', total: 2, count: 1 },
    ],
    total: 9,
  });
  assert.deepStrictEqual(report.summarize([]), { categories: [], total: 0 });
});

check('formatReport renders a summary', () => {
  assert.strictEqual(typeof report.formatReport, 'function');
  const summary = { categories: [{ category: 'x', total: 1.005, count: 3 }], total: 1.005 };
  assert.strictEqual(report.formatReport(summary), 'x: ' + (1.005).toFixed(2) + ' (3)\nTOTAL: ' + (1.005).toFixed(2) + '\n');
  assert.strictEqual(report.formatReport({ categories: [], total: 0 }, 2), 'TOTAL: 0.00\nskipped lines: 2\n');
});

check('buildReport is composed of the three functions', () => {
  const source = fs.readFileSync(path.join(root, 'report.js'), 'utf8');
  const body = source.slice(Math.max(0, source.indexOf('function buildReport')));
  for (const name of ['parseRows', 'summarize', 'formatReport']) {
    assert.ok(body.includes(name + '('), `buildReport does not call ${name}`);
  }
});

if (failures.length > 0) {
  console.error(failures.join('\n'));
  console.error(`${failures.length} check(s) failed`);
  process.exit(1);
}
console.log('all checks passed');

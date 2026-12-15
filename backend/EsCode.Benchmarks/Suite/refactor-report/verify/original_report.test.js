'use strict';
// Run with: node report.test.js
const assert = require('node:assert');
const { buildReport } = require('./report.js');

const sample = [
  '# name,category,amount',
  'coffee,Food,3.50',
  'bus,transport,2.40',
  'lunch,food,11',
  '',
  'broken line',
  'book,Leisure,12.00',
  'tram,Transport,2.40',
  'gift,leisure,abc',
].join('\n');

assert.strictEqual(
  buildReport(sample),
  'food: 14.50 (2)\nleisure: 12.00 (1)\ntransport: 4.80 (2)\nTOTAL: 31.30\nskipped lines: 2\n',
);
assert.strictEqual(buildReport(''), 'TOTAL: 0.00\n');
assert.strictEqual(buildReport('a,x,1\nb,y,1\n'), 'x: 1.00 (1)\ny: 1.00 (1)\nTOTAL: 2.00\n');

console.log('report tests passed');

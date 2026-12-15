// ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
'use strict';
const assert = require('node:assert');
const path = require('node:path');

const { createTodoList } = require(path.join(__dirname, '..', 'todo.js'));
const failures = [];

function check(name, body) {
  try {
    body();
  } catch (error) {
    failures.push(`${name}: ${error.message}`);
  }
}

check('add returns trimmed items with increasing ids', () => {
  const list = createTodoList();
  assert.deepStrictEqual(list.add('  buy milk '), { id: 1, title: 'buy milk', done: false });
  assert.deepStrictEqual(list.add('walk'), { id: 2, title: 'walk', done: false });
});

check('add rejects empty or non-string titles', () => {
  const list = createTodoList();
  for (const bad of ['', '   ', null, undefined, 42]) {
    assert.throws(() => list.add(bad), /title required/);
  }
  assert.deepStrictEqual(list.stats(), { total: 0, open: 0, done: 0 });
});

check('complete and remove report whether the item existed', () => {
  const list = createTodoList();
  list.add('a');
  assert.strictEqual(list.complete(1), true);
  assert.strictEqual(list.complete(9), false);
  assert.strictEqual(list.remove(1), true);
  assert.strictEqual(list.remove(1), false);
});

check('ids are never reused', () => {
  const list = createTodoList();
  list.add('a');
  list.add('b');
  list.remove(2);
  assert.strictEqual(list.add('c').id, 3);
});

check('list filters and keeps insertion order', () => {
  const list = createTodoList();
  list.add('a');
  list.add('b');
  list.add('c');
  list.complete(2);
  assert.deepStrictEqual(list.list().map((item) => item.title), ['a', 'b', 'c']);
  assert.deepStrictEqual(list.list('all').length, 3);
  assert.deepStrictEqual(list.list('open').map((item) => item.id), [1, 3]);
  assert.deepStrictEqual(list.list('done'), [{ id: 2, title: 'b', done: true }]);
  assert.throws(() => list.list('later'), /unknown filter/);
});

check('returned items are copies', () => {
  const list = createTodoList();
  const added = list.add('a');
  added.title = 'changed';
  list.list()[0].done = true;
  assert.deepStrictEqual(list.list(), [{ id: 1, title: 'a', done: false }]);
});

check('stats count open and done items', () => {
  const list = createTodoList();
  list.add('a');
  list.add('b');
  list.add('c');
  list.complete(1);
  list.remove(3);
  assert.deepStrictEqual(list.stats(), { total: 2, open: 1, done: 1 });
});

check('serialize round-trips the list and the next id', () => {
  const list = createTodoList();
  list.add('a');
  list.add('b');
  list.complete(1);
  list.remove(2);
  const text = list.serialize();
  assert.strictEqual(typeof text, 'string');
  JSON.parse(text);
  const copy = createTodoList(text);
  assert.deepStrictEqual(copy.list(), [{ id: 1, title: 'a', done: true }]);
  assert.strictEqual(copy.add('c').id, 3);
  assert.strictEqual(list.list().length, 1);
});

if (failures.length > 0) {
  console.error(failures.join('\n'));
  console.error(`${failures.length} check(s) failed`);
  process.exit(1);
}
console.log('all checks passed');

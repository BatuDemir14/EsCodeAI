// ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
'use strict';
const assert = require('node:assert');
const path = require('node:path');

const { createGame } = require(path.join(__dirname, '..', 'blocks.js'));
const failures = [];

function check(name, body) {
  try {
    body();
  } catch (error) {
    failures.push(`${name}: ${error.message}`);
  }
}

const BAR2 = [[0, 0], [1, 0]];
const BAR3 = [[0, 0], [1, 0], [2, 0]];
const SQUARE = [[0, 0], [1, 0], [0, 1], [1, 1]];
const CORNER = [[0, 0], [0, 1], [1, 1]];
const DOT = [[0, 0]];

const filled = (game) => game.cells().flat().reduce((sum, cell) => sum + cell, 0);

check('a new game is empty', () => {
  const game = createGame({ width: 4, height: 3 });
  assert.deepStrictEqual(game.cells(), [[0, 0, 0, 0], [0, 0, 0, 0], [0, 0, 0, 0]]);
  assert.deepStrictEqual(game.activeCells(), []);
  assert.strictEqual(game.score(), 0);
  assert.strictEqual(game.linesCleared(), 0);
  assert.strictEqual(game.isGameOver(), false);
});

check('spawn centres the bounding box at the top', () => {
  const game = createGame({ width: 6, height: 5 });
  assert.strictEqual(game.spawn(BAR2), true);
  assert.deepStrictEqual(game.activeCells(), [[2, 0], [3, 0]]);
  const odd = createGame({ width: 6, height: 5 });
  odd.spawn(BAR3);
  assert.deepStrictEqual(odd.activeCells(), [[1, 0], [2, 0], [3, 0]]);
  assert.strictEqual(filled(game), 0, 'the active piece is not part of cells()');
});

check('spawn while a piece is active throws', () => {
  const game = createGame({ width: 6, height: 5 });
  game.spawn(DOT);
  assert.throws(() => game.spawn(DOT), Error);
});

check('move stops at the walls', () => {
  const game = createGame({ width: 4, height: 4 });
  game.spawn(BAR2);
  assert.strictEqual(game.move(-1), true);
  assert.strictEqual(game.move(-1), false);
  assert.deepStrictEqual(game.activeCells(), [[0, 0], [1, 0]]);
  assert.strictEqual(game.move(1), true);
  assert.strictEqual(game.move(1), true);
  assert.strictEqual(game.move(1), false);
  assert.deepStrictEqual(game.activeCells(), [[2, 0], [3, 0]]);
});

check('tick moves down and then settles', () => {
  const game = createGame({ width: 4, height: 3 });
  game.spawn(DOT);
  assert.deepStrictEqual(game.tick(), { locked: false, cleared: 0 });
  assert.deepStrictEqual(game.tick(), { locked: false, cleared: 0 });
  assert.deepStrictEqual(game.activeCells(), [[1, 2]]);
  assert.deepStrictEqual(game.tick(), { locked: true, cleared: 0 });
  assert.deepStrictEqual(game.activeCells(), []);
  assert.deepStrictEqual(game.cells(), [[0, 0, 0, 0], [0, 0, 0, 0], [0, 1, 0, 0]]);
  assert.strictEqual(game.score(), 0);
});

check('actions without an active piece throw', () => {
  const game = createGame({ width: 4, height: 3 });
  for (const action of [() => game.move(1), () => game.rotate(), () => game.tick(), () => game.drop()]) {
    assert.throws(action, Error);
  }
});

check('drop reports the distance and scores one point per row', () => {
  const game = createGame({ width: 4, height: 5 });
  game.spawn(SQUARE);
  assert.deepStrictEqual(game.drop(), { locked: true, cleared: 0, distance: 3 });
  assert.strictEqual(game.score(), 3);
  game.spawn(SQUARE);
  assert.deepStrictEqual(game.drop(), { locked: true, cleared: 0, distance: 1 });
  assert.strictEqual(game.score(), 4);
});

check('pieces stack and block sideways moves', () => {
  const game = createGame({ width: 4, height: 4 });
  game.spawn(SQUARE);
  game.move(-1);
  game.drop();
  game.spawn(DOT);
  game.tick();
  assert.deepStrictEqual(game.activeCells(), [[1, 1]]);
  assert.deepStrictEqual(game.tick(), { locked: true, cleared: 0 }, 'the dot rests on the square');
  game.spawn(DOT);
  game.move(1);
  game.drop();
  assert.deepStrictEqual(game.cells(), [[0, 0, 0, 0], [0, 1, 0, 0], [1, 1, 0, 0], [1, 1, 1, 0]]);
  game.spawn(DOT);
  game.move(1);
  game.tick();
  game.tick();
  assert.deepStrictEqual(game.activeCells(), [[2, 2]]);
  assert.strictEqual(game.move(-1), false, 'blocked by a settled cell');
});

check('rotate turns clockwise inside the bounding box', () => {
  const game = createGame({ width: 6, height: 6 });
  game.spawn(CORNER);
  game.tick();
  assert.deepStrictEqual(game.activeCells(), [[2, 1], [2, 2], [3, 2]]);
  assert.strictEqual(game.rotate(), true);
  assert.deepStrictEqual(game.activeCells(), [[2, 1], [3, 1], [2, 2]]);
  assert.strictEqual(game.rotate(), true);
  assert.deepStrictEqual(game.activeCells(), [[2, 1], [3, 1], [3, 2]]);
  assert.strictEqual(game.rotate(), true);
  assert.strictEqual(game.rotate(), true);
  assert.deepStrictEqual(game.activeCells(), [[2, 1], [2, 2], [3, 2]]);
});

check('rotate is refused when it would leave the grid', () => {
  const game = createGame({ width: 3, height: 3 });
  game.spawn(BAR3);
  game.tick();
  game.tick();
  assert.strictEqual(game.rotate(), false);
  assert.deepStrictEqual(game.activeCells(), [[0, 2], [1, 2], [2, 2]]);
});

check('a full row is removed and rows above fall', () => {
  const game = createGame({ width: 4, height: 4 });
  game.spawn(BAR2);
  game.move(-1);
  game.drop();
  game.spawn(DOT);
  game.move(-1);
  game.drop();
  game.spawn(BAR2);
  game.move(1);
  const result = game.drop();
  assert.deepStrictEqual(result, { locked: true, cleared: 1, distance: 3 });
  assert.deepStrictEqual(game.cells(), [[0, 0, 0, 0], [0, 0, 0, 0], [0, 0, 0, 0], [1, 0, 0, 0]]);
  assert.strictEqual(game.linesCleared(), 1);
  assert.strictEqual(game.score(), 3 + 2 + 3 + 10);
});

check('two rows at once score 10 * 2 * 2', () => {
  const game = createGame({ width: 4, height: 4 });
  game.spawn(SQUARE);
  game.move(-1);
  game.drop();
  game.spawn(SQUARE);
  game.move(1);
  const result = game.drop();
  assert.strictEqual(result.cleared, 2);
  assert.strictEqual(filled(game), 0);
  assert.strictEqual(game.linesCleared(), 2);
  assert.strictEqual(game.score(), 2 + 2 + 40);
});

check('the game ends when a new piece does not fit', () => {
  const game = createGame({ width: 2, height: 2 });
  assert.strictEqual(game.spawn(DOT), true);
  game.drop();
  assert.strictEqual(game.spawn(DOT), true);
  game.drop();
  assert.strictEqual(game.isGameOver(), false);
  assert.strictEqual(game.spawn(DOT), false);
  assert.strictEqual(game.isGameOver(), true);
  assert.deepStrictEqual(game.activeCells(), []);
  assert.throws(() => game.spawn(DOT), Error);
});

check('cells() returns a copy', () => {
  const game = createGame({ width: 2, height: 2 });
  game.cells()[0][0] = 1;
  assert.strictEqual(filled(game), 0);
});

if (failures.length > 0) {
  console.error(failures.join('\n'));
  console.error(`${failures.length} check(s) failed`);
  process.exit(1);
}
console.log('all checks passed');

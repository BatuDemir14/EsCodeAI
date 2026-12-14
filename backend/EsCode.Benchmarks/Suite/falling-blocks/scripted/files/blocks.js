'use strict';

function createGame({ width, height }) {
  let grid = Array.from({ length: height }, () => new Array(width).fill(0));
  let piece = null;
  let score = 0;
  let lines = 0;
  let gameOver = false;

  const absolute = (shape, left, top) => shape.map(([x, y]) => [left + x, top + y]);

  const fits = (shape, left, top) =>
    absolute(shape, left, top).every(
      ([x, y]) => x >= 0 && x < width && y >= 0 && y < height && grid[y][x] === 0,
    );

  const requirePiece = () => {
    if (!piece) throw new Error('no active piece');
  };

  const settle = () => {
    for (const [x, y] of absolute(piece.shape, piece.left, piece.top)) {
      grid[y][x] = 1;
    }
    piece = null;
    const kept = grid.filter((row) => row.some((cell) => cell === 0));
    const cleared = height - kept.length;
    while (kept.length < height) {
      kept.unshift(new Array(width).fill(0));
    }
    grid = kept;
    lines += cleared;
    score += 10 * cleared * cleared;
    return cleared;
  };

  const tick = () => {
    requirePiece();
    if (fits(piece.shape, piece.left, piece.top + 1)) {
      piece.top += 1;
      return { locked: false, cleared: 0 };
    }
    return { locked: true, cleared: settle() };
  };

  return {
    spawn(shape) {
      if (piece) throw new Error('a piece is already active');
      if (gameOver) throw new Error('the game is over');
      const cells = shape.map(([x, y]) => [x, y]);
      const shapeWidth = Math.max(...cells.map(([x]) => x)) + 1;
      const left = Math.floor((width - shapeWidth) / 2);
      if (!fits(cells, left, 0)) {
        gameOver = true;
        return false;
      }
      piece = { shape: cells, left, top: 0 };
      return true;
    },
    move(dx) {
      requirePiece();
      if (!fits(piece.shape, piece.left + dx, piece.top)) return false;
      piece.left += dx;
      return true;
    },
    rotate() {
      requirePiece();
      const shapeHeight = Math.max(...piece.shape.map(([, y]) => y)) + 1;
      const turned = piece.shape.map(([x, y]) => [shapeHeight - 1 - y, x]);
      if (!fits(turned, piece.left, piece.top)) return false;
      piece.shape = turned;
      return true;
    },
    tick,
    drop() {
      requirePiece();
      let distance = 0;
      for (;;) {
        const step = tick();
        if (step.locked) {
          score += distance;
          return { locked: true, cleared: step.cleared, distance };
        }
        distance += 1;
      }
    },
    cells: () => grid.map((row) => row.slice()),
    activeCells: () =>
      piece
        ? absolute(piece.shape, piece.left, piece.top).sort((a, b) => a[1] - b[1] || a[0] - b[0])
        : [],
    score: () => score,
    linesCleared: () => lines,
    isGameOver: () => gameOver,
  };
}

module.exports = { createGame };

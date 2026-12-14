'use strict';

function createTodoList(serialized) {
  let items = [];
  let nextId = 1;

  if (typeof serialized === 'string') {
    const state = JSON.parse(serialized);
    items = state.items.map((item) => ({ ...item }));
    nextId = state.nextId;
  }

  const find = (id) => items.find((item) => item.id === id);

  return {
    add(title) {
      if (typeof title !== 'string' || title.trim() === '') {
        throw new Error('title required');
      }
      const item = { id: nextId++, title: title.trim(), done: false };
      items.push(item);
      return { ...item };
    },
    complete(id) {
      const item = find(id);
      if (!item) return false;
      item.done = true;
      return true;
    },
    remove(id) {
      const before = items.length;
      items = items.filter((item) => item.id !== id);
      return items.length < before;
    },
    list(filter = 'all') {
      if (!['all', 'open', 'done'].includes(filter)) {
        throw new Error('unknown filter');
      }
      return items
        .filter((item) => filter === 'all' || item.done === (filter === 'done'))
        .map((item) => ({ ...item }));
    },
    stats() {
      const done = items.filter((item) => item.done).length;
      return { total: items.length, open: items.length - done, done };
    },
    serialize() {
      return JSON.stringify({ nextId, items });
    },
  };
}

module.exports = { createTodoList };

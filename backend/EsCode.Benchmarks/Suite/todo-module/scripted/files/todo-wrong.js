'use strict';

// Deliberately incomplete: ids are reused after a removal and nothing can be filtered or serialized.
function createTodoList() {
  const items = [];
  return {
    add(title) {
      const item = { id: items.length + 1, title, done: false };
      items.push(item);
      return item;
    },
    complete(id) {
      const item = items.find((entry) => entry.id === id);
      if (item) item.done = true;
      return Boolean(item);
    },
    remove(id) {
      const index = items.findIndex((entry) => entry.id === id);
      if (index >= 0) items.splice(index, 1);
      return index >= 0;
    },
    list() {
      return items;
    },
    stats() {
      return { total: items.length };
    },
  };
}

module.exports = { createTodoList };

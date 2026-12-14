import type { ChatMessage } from '../../types/api';
import type { TodoItem } from '../../types/todos';

/** The session's current to-do list: the one on the latest message that carries one (as the backend stores it). */
export function currentTodos(messages: ChatMessage[] | undefined): TodoItem[] | null {
  if (!messages) return null;
  for (let i = messages.length - 1; i >= 0; i--) {
    const todos = messages[i].todos;
    if (todos) return todos;
  }
  return null;
}

/** "3/5" style progress of a list. */
export function todoProgress(items: TodoItem[]): { done: number; total: number } {
  return { done: items.filter((t) => t.status === 'completed').length, total: items.length };
}

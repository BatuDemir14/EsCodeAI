import { describe, expect, it } from 'vitest';
import { makeSession } from '../../test/factories';
import type { ChatMessage } from '../../types/api';
import { beginStream, initialStreamState, reduceStreamEvent } from './streamReducer';
import { currentTodos, todoProgress } from './todos';

const msg = (overrides: Partial<ChatMessage>): ChatMessage => ({
  id: Math.random().toString(36),
  sessionId: 's',
  role: 'assistant',
  content: '',
  modeId: 'agent',
  toolCalls: [],
  contextReferences: [],
  promptTokens: 0,
  completionTokens: 0,
  createdAtUtc: '2026-01-01T00:00:00Z',
  ...overrides
});

describe('agent to-do list state', () => {
  it('the stored list is the one on the latest message that has one, compacted messages included', () => {
    const first = [{ id: '1', content: 'a', status: 'pending' as const }];
    const second = [{ id: '1', content: 'a', status: 'completed' as const }];
    const session = makeSession({
      messages: [
        msg({ todos: first, isCompacted: true }),
        msg({ todos: second, isCompacted: true }),
        msg({ role: 'summary' }),
        msg({ todos: null })
      ]
    });

    expect(currentTodos(session.messages)).toBe(second);
    expect(currentTodos([])).toBeNull();
    expect(todoProgress(second)).toEqual({ done: 1, total: 1 });
  });

  it('a todos event replaces the live list, and a new turn starts without one', () => {
    const todos = [{ id: '1', content: 'a', status: 'in_progress' as const }];

    const next = reduceStreamEvent(initialStreamState, { type: 'todos', todos });
    expect(next.liveTodos).toBe(todos);
    expect(reduceStreamEvent(next, { type: 'todos' }).liveTodos).toBe(todos);
    expect(beginStream(next, 's').liveTodos).toBeNull();
  });
});

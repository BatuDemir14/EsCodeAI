import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useCodeGraphStore } from '../../codeGraph/store';
import { makeGraph, makeTool } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import { MessageItem } from './MessageItem';

const assistantMessage = (overrides: Partial<ChatMessage> = {}): ChatMessage =>
  ({
    id: 'm-1',
    sessionId: 's-1',
    role: 'assistant',
    content: 'Ödeme sistemi dört katmana dokunuyor.',
    modeId: 'agent',
    toolCalls: [],
    contextReferences: [],
    promptTokens: 0,
    completionTokens: 0,
    createdAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  }) as ChatMessage;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('MessageItem with a code_graph result', () => {
  it('shows the graph card next to the answer, outside the collapsed work trace', async () => {
    const tool = makeTool({
      toolName: 'code_graph',
      argumentsJson: '{"query":"payment"}',
      resultContent: '<code_graph>…</code_graph>',
      displayJson: JSON.stringify(makeGraph())
    });
    render(<MessageItem msg={assistantMessage({ toolCalls: [tool] })} isStreaming={false} />);

    expect(screen.getByText('Ödeme sistemi dört katmana dokunuyor.')).toBeInTheDocument();
    const card = await screen.findByRole('region', { name: 'Kod grafiği: payment' });
    expect(within(card).getByText('4 dosya · 4 katman · 3 bağlantı')).toBeInTheDocument();

    await userEvent.click(within(card).getByRole('button', { name: 'Grafik görünümünde aç' }));
    expect(useCodeGraphStore.getState()).toMatchObject({ isOpen: true, query: 'payment' });
  });

  it('shows no card for a message whose tools carry no graph', () => {
    render(<MessageItem msg={assistantMessage({ toolCalls: [makeTool()] })} isStreaming={false} />);

    expect(screen.queryByRole('region', { name: /Kod grafiği/ })).not.toBeInTheDocument();
  });
});

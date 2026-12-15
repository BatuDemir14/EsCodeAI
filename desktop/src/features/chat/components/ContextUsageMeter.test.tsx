import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { useToastStore } from '../../../shared/stores/toastStore';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import { useChatStore } from '../store';
import { ContextUsageMeter } from './ContextUsageMeter';

function assistant(overrides: Partial<ChatMessage>): ChatMessage {
  return {
    id: 'a',
    role: 'assistant',
    content: 'x',
    createdAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  } as ChatMessage;
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ContextUsageMeter', () => {
  it('shows the percentage stored with the last assistant turn', () => {
    useChatStore.setState({
      activeSession: makeSession({ messages: [assistant({ contextUsedTokens: 9200, contextLimitTokens: 22528 })] })
    });

    render(<ContextUsageMeter />);

    const meter = screen.getByTestId('context-usage');
    expect(meter).toHaveTextContent('Bağlam %41');
    expect(meter).toHaveAttribute('aria-valuenow', '41');
    expect(meter.title).toContain('9.2k / 22.5k');
  });

  it('prefers the value of the turn that just ran', () => {
    useChatStore.setState({
      activeSession: makeSession({
        id: 's1',
        messages: [assistant({ contextUsedTokens: 100, contextLimitTokens: 1000 })]
      }),
      resolvedSessionId: 's1',
      contextUsage: { usedTokens: 850, limitTokens: 1000 }
    });

    render(<ContextUsageMeter />);

    expect(screen.getByTestId('context-usage')).toHaveTextContent('Bağlam %85');
  });

  it('shows no percentage before any turn measured the context, but keeps the action', () => {
    useChatStore.setState({ activeSession: makeSession({ messages: [assistant({})] }) });

    render(<ContextUsageMeter />);

    expect(screen.queryByTestId('context-usage')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Özetle' })).toBeEnabled();
  });

  it('renders nothing without an open session', () => {
    const { container } = render(<ContextUsageMeter />);

    expect(container).toBeEmptyDOMElement();
  });

  it('disables "Özetle" while a turn is streaming', () => {
    useChatStore.setState({ activeSession: makeSession({ messages: [assistant({})] }), isStreaming: true });

    render(<ContextUsageMeter />);

    expect(screen.getByRole('button', { name: 'Özetle' })).toBeDisabled();
  });

  it('"Özetle" compacts the session, reloads it and updates the percentage', async () => {
    const before = makeSession({
      id: 's1',
      messages: [assistant({ contextUsedTokens: 900, contextLimitTokens: 1000 })]
    });
    const summary = { id: 'sum', role: 'summary', content: 'özet', compactedMessageCount: 12 } as ChatMessage;
    const after = makeSession({ id: 's1', messages: [summary, ...before.messages] });
    const compact = vi.spyOn(apiClient, 'compactChatSession').mockResolvedValue({
      status: 'Compacted',
      summary,
      compactedMessageIds: [],
      contextUsedTokens: 300,
      contextLimitTokens: 1000
    });
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue(after);
    useChatStore.setState({ activeSession: before });
    render(<ContextUsageMeter />);
    expect(screen.getByTestId('context-usage')).toHaveTextContent('Bağlam %90');

    fireEvent.click(screen.getByRole('button', { name: 'Özetle' }));

    await waitFor(() => expect(screen.getByTestId('context-usage')).toHaveTextContent('Bağlam %30'));
    expect(compact).toHaveBeenCalledWith('s1');
    expect(useChatStore.getState().activeSession).toEqual(after);
    expect(useChatStore.getState().isCompacting).toBe(false);
    expect(useToastStore.getState().message).toContain('Önceki 12 mesaj özetlendi');
  });

  it('"Özetle" shows the backend message and leaves the session alone when nothing was compacted', async () => {
    const session = makeSession({ id: 's1', messages: [assistant({})] });
    vi.spyOn(apiClient, 'compactChatSession').mockResolvedValue({
      status: 'NothingToCompact',
      message: 'Özetlenecek kadar eski mesaj yok.'
    });
    const reload = vi.spyOn(apiClient, 'getChatSession');
    useChatStore.setState({ activeSession: session });
    render(<ContextUsageMeter />);

    fireEvent.click(screen.getByRole('button', { name: 'Özetle' }));

    await waitFor(() => expect(useToastStore.getState().message).toBe('Özetlenecek kadar eski mesaj yok.'));
    expect(reload).not.toHaveBeenCalled();
    expect(useChatStore.getState().activeSession).toBe(session);
  });
});

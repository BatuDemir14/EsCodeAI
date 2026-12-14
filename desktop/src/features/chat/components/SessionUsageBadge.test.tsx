import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import { useChatStore } from '../store';
import { SessionUsageBadge } from './SessionUsageBadge';

function assistant(overrides: Partial<ChatMessage>): ChatMessage {
  return { id: 'm', role: 'assistant', promptTokens: 0, completionTokens: 0, ...overrides } as ChatMessage;
}

beforeEach(() => resetStores());

describe('SessionUsageBadge', () => {
  it('shows the estimated session cost for a model with a price', () => {
    useChatStore.setState({
      activeSession: makeSession({
        messages: [
          assistant({ promptTokens: 10_000, completionTokens: 500, cacheReadTokens: 8000, estimatedCostUsd: 0.0123 }),
          assistant({ promptTokens: 2000, completionTokens: 0, estimatedCostUsd: 0.02 })
        ]
      })
    });

    render(<SessionUsageBadge />);

    const badge = screen.getByTestId('session-usage');
    expect(badge).toHaveTextContent('≈ $0.03 · 12.5k token');
    expect(badge.title).toContain('önbellekten okunan 8000');
    expect(badge.title).toContain('tahmin');
  });

  it('shows tokens only when the model has no price', () => {
    useChatStore.setState({
      activeSession: makeSession({ messages: [assistant({ promptTokens: 700, completionTokens: 50 })] })
    });

    render(<SessionUsageBadge />);

    const badge = screen.getByTestId('session-usage');
    expect(badge).toHaveTextContent('750 token');
    expect(badge.textContent).not.toContain('$');
  });

  it('adds the usage of the running turn until the session is reloaded', () => {
    useChatStore.setState({
      activeSession: makeSession({ id: 's1', messages: [assistant({ promptTokens: 100, estimatedCostUsd: 1 })] }),
      resolvedSessionId: 's1',
      turnUsage: {
        promptTokens: 400,
        completionTokens: 0,
        cacheReadTokens: 0,
        cacheCreationTokens: 0,
        estimatedCostUsd: 0.5
      }
    });

    render(<SessionUsageBadge />);

    expect(screen.getByTestId('session-usage')).toHaveTextContent('≈ $1.50 · 500 token');
  });

  it('marks the cost as partial when some turns have no price', () => {
    useChatStore.setState({
      activeSession: makeSession({
        messages: [assistant({ promptTokens: 100, estimatedCostUsd: 1 }), assistant({ promptTokens: 100 })]
      })
    });

    render(<SessionUsageBadge />);

    const badge = screen.getByTestId('session-usage');
    expect(badge).toHaveTextContent('≈ $1.00+ · 200 token');
    expect(badge.title).toContain('1 yanıtın fiyatı bilinmiyor');
  });

  it('renders nothing before any tokens were used', () => {
    render(<SessionUsageBadge />);

    expect(screen.queryByTestId('session-usage')).not.toBeInTheDocument();
  });
});

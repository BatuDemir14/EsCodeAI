import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import { useChatStore } from '../store';
import { CompactionDivider } from './CompactionDivider';
import { MessageList } from './MessageList';

function msg(id: string, role: ChatMessage['role'], overrides: Partial<ChatMessage> = {}): ChatMessage {
  return {
    id,
    sessionId: 's1',
    role,
    content: `içerik ${id}`,
    modeId: 'agent',
    toolCalls: [],
    contextReferences: [],
    promptTokens: 0,
    completionTokens: 0,
    createdAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  };
}

const summary = msg('sum', 'summary', {
  content: '## User goal\n- sipariş servisini bitir',
  compactedMessageCount: 14,
  compactedFiles: ['src/orders/OrderService.cs']
});

beforeEach(() => resetStores());

describe('CompactionDivider', () => {
  it('shows how many messages were summarised and keeps the summary collapsed', () => {
    render(<CompactionDivider summary={summary} />);

    const toggle = screen.getByRole('button', { name: /Önceki 14 mesaj özetlendi/ });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByTestId('compaction-summary')).not.toBeInTheDocument();
  });

  it('shows the summary and the changed files when clicked, and hides them again', () => {
    render(<CompactionDivider summary={summary} />);
    const toggle = screen.getByRole('button', { name: /Önceki 14 mesaj özetlendi/ });

    fireEvent.click(toggle);

    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByTestId('compaction-summary')).toHaveTextContent('sipariş servisini bitir');
    expect(screen.getByTestId('compaction-files')).toHaveTextContent('src/orders/OrderService.cs');

    fireEvent.click(toggle);
    expect(screen.queryByTestId('compaction-summary')).not.toBeInTheDocument();
  });
});

describe('MessageList with a compacted session', () => {
  it('still shows the summarised messages and draws the divider between them and the recent ones', () => {
    useChatStore.setState({
      activeSession: makeSession({
        messages: [
          msg('m0', 'user', { content: 'eski soru', isCompacted: true }),
          msg('m1', 'assistant', { content: 'eski yanıt', isCompacted: true }),
          summary,
          msg('m2', 'user', { content: 'yeni soru' })
        ]
      })
    });

    render(<MessageList setPrompt={() => {}} onBackgroundClick={() => {}} />);

    expect(screen.getByText('eski soru')).toBeInTheDocument();
    expect(screen.getByText('eski yanıt')).toBeInTheDocument();
    expect(screen.getByText('yeni soru')).toBeInTheDocument();
    expect(document.querySelectorAll('[data-compacted="true"]')).toHaveLength(2);
    const divider = screen.getByTestId('compaction-divider');
    expect(divider).toHaveTextContent('Önceki 14 mesaj özetlendi');
    // Order on screen: old messages, divider, recent message.
    const oldAnswer = screen.getByText('eski yanıt');
    const recent = screen.getByText('yeni soru');
    expect(oldAnswer.compareDocumentPosition(divider) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(divider.compareDocumentPosition(recent) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    // The summary text itself is not rendered as a chat bubble.
    expect(screen.queryByText(/sipariş servisini bitir/)).not.toBeInTheDocument();
  });
});

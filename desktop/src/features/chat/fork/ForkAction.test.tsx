import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import { useWorkspaceStore } from '../../explorer/store';
import { useChatStore } from '../store';
import { ForkAction } from './ForkAction';
import { ForkNotice } from './ForkNotice';

const user = { id: 'u2', sessionId: 'orig', role: 'user', content: 'ikinci', createdAtUtc: '' } as ChatMessage;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useWorkspaceStore.setState({ workspacePath: '/ws', listChatSessions: vi.fn().mockResolvedValue([]) });
  useChatStore.setState({ activeSession: makeSession({ id: 'orig', title: 'Ana' }) });
});

describe('Fork from a user message', () => {
  it('asks first and says that files are not rewound; Vazgeç does nothing', () => {
    const fork = vi.spyOn(apiClient, 'forkChatSession');
    render(<ForkAction msg={user} />);

    fireEvent.click(screen.getByRole('button', { name: /Buradan dallan/ }));

    const dialog = screen.getByRole('dialog', { name: 'Bu mesajdan yeni dal oluştur' });
    expect(dialog).toHaveAccessibleDescription(/Dosyalar geri alınmaz/);
    expect(screen.getByRole('button', { name: 'Vazgeç' })).toHaveFocus();
    fireEvent.click(screen.getByRole('button', { name: 'Vazgeç' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(fork).not.toHaveBeenCalled();
  });

  it('Dallan forks and opens the branch in a new tab', async () => {
    vi.spyOn(apiClient, 'forkChatSession').mockResolvedValue({
      status: 'Forked',
      session: makeSession({ id: 'fork', forkedFromSessionId: 'orig' }),
      prompt: 'ikinci'
    });
    render(<ForkAction msg={user} />);

    fireEvent.click(screen.getByRole('button', { name: /Buradan dallan/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Dallan' }));

    await waitFor(() => expect(useChatStore.getState().activeSession?.id).toBe('fork'));
    expect(useChatStore.getState().tabOrder).toHaveLength(2);
  });

  it('a forked chat tells where it came from and that files and restore points were not carried', () => {
    useChatStore.setState({
      sessions: [makeSession({ id: 'orig', title: 'Ana' })],
      activeSession: makeSession({ id: 'fork', forkedFromSessionId: 'orig' })
    });
    render(<ForkNotice />);

    const note = screen.getByRole('note');
    expect(note).toHaveTextContent('“Ana” sohbetten dallandı');
    expect(note).toHaveTextContent('Dosyalar dallanma anına geri alınmadı');
    expect(note).toHaveTextContent('geri yükleme noktaları asıl sohbette kalır');
  });
});

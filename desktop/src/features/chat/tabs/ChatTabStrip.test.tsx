import { act, fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { useChatStore } from '../store';
import { ChatTabStrip } from './ChatTabStrip';

const chat = () => useChatStore.getState();

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useWorkspaceStore.setState({
    workspacePath: '/ws',
    roots: [],
    refresh: vi.fn().mockResolvedValue(undefined),
    listChatSessions: vi.fn().mockResolvedValue([])
  });
});

describe('ChatTabStrip', () => {
  it('shows one tab per open chat, selects on click and opens a new one with +', () => {
    useChatStore.setState({ activeSession: makeSession({ title: 'Birinci' }) });
    render(<ChatTabStrip />);

    fireEvent.click(screen.getByRole('button', { name: 'Yeni sohbet sekmesi' }));

    const tabs = screen.getAllByRole('tab');
    expect(tabs.map((t) => t.textContent)).toEqual(['Birinci', 'Yeni Sohbet']);
    expect(tabs[1]).toHaveAttribute('aria-selected', 'true');
    fireEvent.click(tabs[0]);
    expect(screen.getAllByRole('tab')[0]).toHaveAttribute('aria-selected', 'true');
    expect(chat().activeSession?.title).toBe('Birinci');
  });

  it('marks a tab whose turn is streaming, keeps it streaming on switch and asks before closing it', async () => {
    let finish: () => void = () => undefined;
    const stream = vi.spyOn(apiClient, 'streamChatTurn').mockImplementation(
      (_p, onEvent, signal) =>
        new Promise<void>((resolve, reject) => {
          onEvent({ type: 'session', text: 's1' });
          finish = resolve;
          signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')));
        })
    );
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue(makeSession({ id: 's1', title: 'Uzun iş' }));
    render(<ChatTabStrip />);

    act(() => chat().sendMessage('Uzun iş', []));
    act(() => void chat().openTab());

    const running = screen.getAllByRole('tab')[0];
    expect(running).toHaveAccessibleName('Uzun iş (yanıt yazılıyor)');
    expect(running).toHaveAttribute('aria-selected', 'false');

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    fireEvent.click(screen.getByRole('button', { name: 'Sekmeyi kapat: Uzun iş' }));
    expect(confirm).toHaveBeenCalled();
    expect(screen.getAllByRole('tab')).toHaveLength(2);

    await act(async () => {
      finish();
      await new Promise((r) => setTimeout(r, 0));
    });
    expect(screen.getAllByRole('tab')[0]).toHaveAccessibleName('Uzun iş');
    expect(stream).toHaveBeenCalledTimes(1);
  });

  it('moves between tabs with the arrow keys and closes one with Delete', () => {
    render(<ChatTabStrip />);
    act(() => void chat().openTab());
    act(() => void chat().openTab());
    const ids = chat().tabOrder;

    fireEvent.keyDown(screen.getAllByRole('tab')[2], { key: 'ArrowRight' });
    expect(chat().activeTabId).toBe(ids[0]);
    expect(document.activeElement).toBe(screen.getAllByRole('tab')[0]);
    fireEvent.keyDown(screen.getAllByRole('tab')[0], { key: 'ArrowLeft' });
    expect(chat().activeTabId).toBe(ids[2]);
    fireEvent.keyDown(screen.getAllByRole('tab')[2], { key: 'Delete' });

    expect(chat().tabOrder).toEqual(ids.slice(0, 2));
    expect(screen.getAllByRole('tab')).toHaveLength(2);
  });
});

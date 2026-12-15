import { createRef } from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useChatStore } from '../store';
import { ChatHistoryDrawer } from './ChatHistoryDrawer';

const recent = (minutesAgo: number) => new Date(Date.now() - minutesAgo * 60_000).toISOString();

function renderDrawer(onClose = vi.fn()) {
  render(<ChatHistoryDrawer onClose={onClose} searchInputRef={createRef<HTMLInputElement>()} />);
  return onClose;
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useChatStore.setState({
    sessions: [
      makeSession({ id: 'a', title: 'Ödeme hatası', updatedAtUtc: recent(1) }),
      makeSession({ id: 'b', title: 'Eski iş', updatedAtUtc: '2020-01-01T00:00:00Z' }),
      makeSession({ id: 'p', title: 'Önemli', updatedAtUtc: '2020-01-02T00:00:00Z', isPinned: true })
    ]
  });
});

describe('ChatHistoryDrawer', () => {
  it('lists pinned sessions first, then the date groups, under labelled headings', () => {
    renderDrawer();

    const headings = screen.getAllByRole('heading').map((h) => h.textContent);
    expect(headings).toEqual(['Sabitlenenler', 'Bugün', 'Daha eski']);
    const pinned = screen.getByRole('region', { name: 'Sabitlenenler' });
    expect(within(pinned).getByText('Önemli')).toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: 'Bugün' })).getByText('Ödeme hatası')).toBeInTheDocument();
  });

  it('renames a session in place: Enter stores the new title, which the list then shows', async () => {
    const rename = vi.spyOn(apiClient, 'renameChatSession').mockResolvedValue({ id: 'a', title: 'Sepet' });
    renderDrawer();

    fireEvent.click(within(screen.getByTestId('history-item-a')).getByRole('button', { name: 'Yeniden adlandır' }));
    const input = screen.getByRole('textbox', { name: 'Sohbet adı' });
    expect(input).toHaveValue('Ödeme hatası');
    fireEvent.change(input, { target: { value: '  Sepet  ' } });
    fireEvent.keyDown(input, { key: 'Enter' });

    await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Sohbet adı' })).not.toBeInTheDocument());
    expect(rename).toHaveBeenCalledWith('a', 'Sepet');
    expect(screen.getByText('Sepet')).toBeInTheDocument();
    expect(useChatStore.getState().sessions.find((s) => s.id === 'a')?.title).toBe('Sepet');
  });

  it('Escape cancels a rename without calling the backend', () => {
    const rename = vi.spyOn(apiClient, 'renameChatSession');
    renderDrawer();

    fireEvent.click(within(screen.getByTestId('history-item-b')).getByRole('button', { name: 'Yeniden adlandır' }));
    const input = screen.getByRole('textbox', { name: 'Sohbet adı' });
    fireEvent.change(input, { target: { value: 'Başka' } });
    fireEvent.keyDown(input, { key: 'Escape' });

    expect(rename).not.toHaveBeenCalled();
    expect(screen.getByText('Eski iş')).toBeInTheDocument();
  });

  it('pinning moves a session into the pinned group; unpinning moves it back', async () => {
    const pin = vi.spyOn(apiClient, 'setChatSessionPinned').mockResolvedValue({ id: 'b', isPinned: true });
    renderDrawer();

    const pinButton = within(screen.getByTestId('history-item-b')).getByRole('button', { name: 'Sabitle' });
    expect(pinButton).toHaveAttribute('aria-pressed', 'false');
    fireEvent.click(pinButton);

    await waitFor(() =>
      expect(within(screen.getByRole('region', { name: 'Sabitlenenler' })).getByText('Eski iş')).toBeInTheDocument()
    );
    expect(pin).toHaveBeenCalledWith('b', true);

    fireEvent.click(within(screen.getByTestId('history-item-b')).getByRole('button', { name: 'Sabitlemeyi kaldır' }));
    await waitFor(() =>
      expect(within(screen.getByRole('region', { name: 'Daha eski' })).getByText('Eski iş')).toBeInTheDocument()
    );
    expect(pin).toHaveBeenLastCalledWith('b', false);
  });

  it('opens a session in a new tab from its row', async () => {
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue(makeSession({ id: 'b', title: 'Eski iş' }));
    useChatStore.setState({ activeSession: makeSession({ id: 'a', title: 'Ödeme hatası' }) });
    const onClose = renderDrawer();

    fireEvent.click(within(screen.getByTestId('history-item-b')).getByRole('button', { name: 'Yeni sekmede aç' }));

    await waitFor(() => expect(useChatStore.getState().activeSession?.id).toBe('b'));
    expect(useChatStore.getState().tabOrder).toHaveLength(2);
    expect(onClose).toHaveBeenCalled();
  });

  it('search filters across the groups', () => {
    renderDrawer();

    fireEvent.change(screen.getByRole('textbox', { name: 'Eski sohbetlerde ara' }), { target: { value: 'önem' } });

    expect(screen.getAllByRole('heading').map((h) => h.textContent)).toEqual(['Sabitlenenler']);
  });
});

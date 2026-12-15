import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useChatStore } from '../store';
import { EditableSessionTitle } from './EditableSessionTitle';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('EditableSessionTitle', () => {
  it('renames the open chat from the header', async () => {
    const rename = vi.spyOn(apiClient, 'renameChatSession').mockResolvedValue({ id: 's1', title: 'Yeni ad' });
    useChatStore.setState({ activeSession: makeSession({ id: 's1', title: 'Eski ad' }) });
    render(<EditableSessionTitle />);

    fireEvent.click(screen.getByRole('button', { name: 'Sohbeti yeniden adlandır' }));
    fireEvent.change(screen.getByRole('textbox', { name: 'Sohbet adı' }), { target: { value: 'Yeni ad' } });
    fireEvent.keyDown(screen.getByRole('textbox', { name: 'Sohbet adı' }), { key: 'Enter' });

    await waitFor(() => expect(screen.getByText('Yeni ad')).toBeInTheDocument());
    expect(rename).toHaveBeenCalledWith('s1', 'Yeni ad');
  });

  it('a new chat (not stored yet) has no rename button', () => {
    render(<EditableSessionTitle />);
    expect(screen.getByText('Yeni Sohbet')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sohbeti yeniden adlandır' })).not.toBeInTheDocument();
  });
});

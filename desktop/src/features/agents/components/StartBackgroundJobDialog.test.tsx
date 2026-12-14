import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeRoot } from '../../../test/factories';
import { StartBackgroundJobDialog } from './StartBackgroundJobDialog';

const api = vi.hoisted(() => ({ checkRoot: vi.fn(), start: vi.fn(), getJobs: vi.fn() }));
vi.mock('../../../services/backgroundJobsApi', () => ({ backgroundJobsApi: api }));

const roots = [makeRoot('docs', { id: 'r1' }), makeRoot('api', { id: 'r2' })];

function renderDialog(onClose = vi.fn()) {
  render(
    <StartBackgroundJobDialog
      initialPrompt="Testleri düzelt"
      workspaceId="w1"
      roots={roots}
      modeId="agent"
      providerId="p"
      modelId="m"
      onClose={onClose}
    />
  );
  return onClose;
}

describe('StartBackgroundJobDialog', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    api.getJobs.mockResolvedValue([]);
  });

  it('disables the start and shows why when the root is not a Git repository', async () => {
    api.checkRoot.mockResolvedValue({ available: false, reason: 'Bu kök bir Git deposu değil.', branch: null });
    renderDialog();

    expect(await screen.findByRole('alert')).toHaveTextContent('Git deposu değil');
    expect(screen.getByRole('button', { name: 'Başlat' })).toBeDisabled();
    expect(screen.getByText(/Commit edilmemiş değişiklikleriniz çalışma kopyasına taşınmaz/)).toBeInTheDocument();
  });

  it('starts the job on the chosen root by its id', async () => {
    api.checkRoot.mockResolvedValue({ available: true, reason: null, branch: 'main' });
    api.start.mockResolvedValue({
      success: true,
      message: 'Arka plan işi başlatıldı.',
      job: null,
      conflictingFiles: []
    });
    const onClose = renderDialog();

    await userEvent.selectOptions(screen.getByLabelText('İşin çalışacağı kök'), 'r2');
    await waitFor(() => expect(api.checkRoot).toHaveBeenLastCalledWith('w1', 'r2'));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Başlat' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Başlat' }));

    await waitFor(() => expect(onClose).toHaveBeenCalledWith(true));
    expect(api.start).toHaveBeenCalledWith({
      prompt: 'Testleri düzelt',
      modeId: 'agent',
      providerId: 'p',
      model: 'm',
      workspaceId: 'w1',
      rootId: 'r2',
      isolation: 'worktree'
    });
  });
});

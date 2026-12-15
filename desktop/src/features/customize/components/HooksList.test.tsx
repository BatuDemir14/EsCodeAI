import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hooksApi } from '../../../services/hooksApi';
import { makeRoot } from '../../../test/factories';
import type { HookDto, HookList } from '../../../types/hooks';
import { useWorkspaceStore } from '../../explorer/store';
import { HooksList } from './HooksList';

vi.mock('../../../services/hooksApi', () => ({
  hooksApi: {
    list: vi.fn(),
    approve: vi.fn(),
    revoke: vi.fn(),
    setEnabled: vi.fn(),
    saveEntry: vi.fn(),
    deleteEntry: vi.fn()
  }
}));

const hook = (overrides: Partial<HookDto>): HookDto => ({
  key: 'k',
  event: 'PostToolUse',
  matcher: null,
  command: 'node lint.js',
  args: null,
  shell: false,
  cwd: null,
  env: {},
  timeoutSeconds: 30,
  enabled: true,
  lastRun: null,
  ...overrides
});

const list: HookList = {
  files: [
    {
      source: 'user',
      rootPath: null,
      filePath: '/data/hooks.json',
      fingerprint: 'fu',
      approved: true,
      hooks: [hook({ key: 'u1', matcher: 'write_file', command: 'npx prettier --write $ESCODE_FILE_PATH' })]
    },
    {
      source: 'workspace',
      rootPath: '/ws/app',
      filePath: '/ws/app/.escode/hooks.json',
      fingerprint: 'fw',
      approved: false,
      hooks: [hook({ key: 'w1', event: 'Stop', command: 'node check.js' })]
    }
  ],
  problems: []
};

describe('HooksList', () => {
  beforeEach(() => {
    vi.mocked(hooksApi.list).mockResolvedValue(list);
    vi.mocked(hooksApi.saveEntry).mockResolvedValue({ key: 'new', needsApproval: true });
    vi.mocked(hooksApi.deleteEntry).mockResolvedValue(undefined);
    useWorkspaceStore.setState({ workspaceId: '', workspacePath: '/ws/app', roots: [makeRoot('app')] });
  });

  afterEach(() => vi.restoreAllMocks());

  it('lists every hook as one row with its scope, and shows that project hooks wait for approval', async () => {
    render(<HooksList />);

    expect(await screen.findByText('Araç sonrası · write_file')).toBeInTheDocument();
    expect(screen.getByText('Tur bitince')).toBeInTheDocument();
    expect(screen.getByText('kullanıcı')).toBeInTheDocument();
    expect(screen.getByText('proje')).toBeInTheDocument();
    expect(screen.getByText(/onay bekliyor/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'İncele ve onayla' })).toBeInTheDocument();
  });

  it('adds a project hook through the editor; the backend gets the open root', async () => {
    const user = userEvent.setup();
    render(<HooksList />);
    await screen.findByText('Tur bitince');

    await user.click(screen.getByRole('button', { name: 'Yeni hook' }));
    const form = screen.getByRole('form', { name: 'Yeni hook' });
    await user.type(within(form).getByLabelText('Araç eşleştirici'), 'edit_file');
    await user.type(within(form).getByLabelText('Hook komutu'), 'npx eslint --fix $ESCODE_FILE_PATH');
    await user.click(within(form).getByRole('button', { name: 'Kaydet' }));

    await waitFor(() =>
      expect(hooksApi.saveEntry).toHaveBeenCalledWith(
        expect.objectContaining({
          source: 'workspace',
          workspaceRoot: '/ws/app',
          event: 'PostToolUse',
          matcher: 'edit_file',
          command: 'npx eslint --fix $ESCODE_FILE_PATH',
          shell: false,
          replaceKey: null
        })
      )
    );
  });

  it('does not save without a command', async () => {
    const user = userEvent.setup();
    render(<HooksList />);
    await screen.findByText('Tur bitince');

    await user.click(screen.getByRole('button', { name: 'Yeni hook' }));
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));

    expect(screen.getByRole('alert')).toHaveTextContent('Komut gerekli.');
    expect(hooksApi.saveEntry).not.toHaveBeenCalled();
  });

  it('deletes a hook only after confirmation', async () => {
    const user = userEvent.setup();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    render(<HooksList />);
    await screen.findByText('Tur bitince');

    await user.click(screen.getByRole('button', { name: 'Sil: Tur bitince' }));
    expect(hooksApi.deleteEntry).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Sil: Tur bitince' }));

    expect(confirm).toHaveBeenCalledTimes(2);
    await waitFor(() => expect(hooksApi.deleteEntry).toHaveBeenCalledWith('workspace', '/ws/app', 'w1'));
  });
});

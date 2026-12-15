import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { hooksApi } from '../../../services/hooksApi';
import type { HookList } from '../../../types/hooks';
import { HooksSection } from './HooksSection';

vi.mock('../../../services/hooksApi', () => ({
  hooksApi: { list: vi.fn(), approve: vi.fn(), revoke: vi.fn(), setEnabled: vi.fn() }
}));

const list: HookList = {
  files: [
    {
      source: 'user',
      rootPath: null,
      filePath: '/data/hooks.json',
      fingerprint: 'f-user',
      approved: true,
      hooks: [
        {
          key: 'u1',
          event: 'PostToolUse',
          matcher: 'write_file',
          command: 'npx prettier --write "$ESCODE_FILE_PATH"',
          args: null,
          shell: false,
          cwd: null,
          env: {},
          timeoutSeconds: 30,
          enabled: true,
          lastRun: {
            event: 'PostToolUse',
            source: 'user',
            name: 'npx prettier',
            hookKey: 'u1',
            toolName: 'write_file',
            outcome: 'warning',
            exitCode: 1,
            durationMs: 420,
            message: 'prettier: not found',
            finishedAtUtc: '2026-12-14T10:00:00Z'
          }
        }
      ]
    },
    {
      source: 'workspace',
      rootPath: '/repo',
      filePath: '/repo/.escode/hooks.json',
      fingerprint: 'f-ws',
      approved: false,
      hooks: [
        {
          key: 'w1',
          event: 'Stop',
          matcher: null,
          command: 'node',
          args: ['check.js'],
          shell: false,
          cwd: null,
          env: {},
          timeoutSeconds: 30,
          enabled: true
        }
      ]
    }
  ],
  problems: [{ source: 'workspace', file: '.escode/hooks.json', message: 'Stop #2: "command" gerekli.' }]
};

describe('HooksSection', () => {
  beforeEach(() => {
    vi.mocked(hooksApi.list).mockReset().mockResolvedValue(list);
    vi.mocked(hooksApi.approve).mockReset().mockResolvedValue(undefined);
    vi.mocked(hooksApi.setEnabled).mockReset().mockResolvedValue(undefined);
  });

  it('lists hooks with their source, approval state, last run and problems', async () => {
    render(<HooksSection />);

    expect(await screen.findByText('kullanıcı')).toBeInTheDocument();
    expect(screen.getByText('workspace')).toBeInTheDocument();
    expect(screen.getByText('Onay bekliyor (çalışmaz)')).toBeInTheDocument();
    expect(screen.getByText(/Son çalışma: .* — uyarı \(420 ms\)/)).toBeInTheDocument();
    expect(screen.getByText('prettier: not found')).toBeInTheDocument();
    expect(screen.getByText('Henüz çalışmadı.')).toBeInTheDocument();
    expect(screen.getByText(/"command" gerekli/)).toBeInTheDocument();
  });

  it('approves a project file with the fingerprint that was reviewed', async () => {
    render(<HooksSection />);

    await userEvent.click(await screen.findByRole('button', { name: 'İncele ve onayla' }));
    await userEvent.click(screen.getByRole('button', { name: 'Onayla' }));

    await waitFor(() => expect(hooksApi.approve).toHaveBeenCalledWith('/repo', 'f-ws'));
  });

  it('turns a hook off', async () => {
    render(<HooksSection />);

    await userEvent.click(await screen.findByRole('checkbox', { name: /"check\.js" etkin/ }));

    await waitFor(() => expect(hooksApi.setEnabled).toHaveBeenCalledWith('w1', false));
  });
});

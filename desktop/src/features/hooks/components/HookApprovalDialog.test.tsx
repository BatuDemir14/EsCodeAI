import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { HookFileDto } from '../../../types/hooks';
import { HookApprovalDialog } from './HookApprovalDialog';

const file: HookFileDto = {
  source: 'workspace',
  rootPath: '/repo',
  filePath: '/repo/.escode/hooks.json',
  fingerprint: 'abcdef0123456789abcdef',
  approved: false,
  hooks: [
    {
      key: 'k1',
      event: 'PreToolUse',
      matcher: 'write_file|edit_file',
      command: 'node',
      args: ['tools/guard.js', '--strict mode'],
      shell: false,
      cwd: 'tools',
      env: { LINT_LEVEL: 'warn' },
      timeoutSeconds: 10,
      enabled: true
    }
  ]
};

describe('HookApprovalDialog', () => {
  it('shows the exact definition: event, matcher, full command, cwd, project env values and time limit', () => {
    render(<HookApprovalDialog file={file} onApprove={vi.fn()} onClose={vi.fn()} />);

    expect(screen.getByRole('dialog', { name: "Proje hook'larını onayla" })).toBeInTheDocument();
    expect(screen.getByText('write_file|edit_file')).toBeInTheDocument();
    expect(screen.getByText('node tools/guard.js "--strict mode"')).toBeInTheDocument();
    expect(screen.getByText('tools')).toBeInTheDocument();
    expect(screen.getByText(/Projeden gelen ortam değişkenleri/)).toBeInTheDocument();
    expect(screen.getByText('LINT_LEVEL')).toBeInTheDocument();
    expect(screen.getByText('warn')).toBeInTheDocument();
    expect(screen.getByText(/zaman sınırı 10 sn/)).toBeInTheDocument();
    expect(screen.getByText('abcdef0123456789')).toBeInTheDocument();
  });

  it('approves on confirm and shows a refusal (e.g. the file changed) without closing', async () => {
    const onApprove = vi.fn().mockRejectedValueOnce(new Error('Hook dosyası gösterildikten sonra değişti'));
    const onClose = vi.fn();
    render(<HookApprovalDialog file={file} onApprove={onApprove} onClose={onClose} />);

    await userEvent.click(screen.getByRole('button', { name: 'Onayla' }));

    expect(onApprove).toHaveBeenCalledTimes(1);
    expect(await screen.findByRole('alert')).toHaveTextContent('değişti');
    expect(onClose).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'Vazgeç' }));
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});

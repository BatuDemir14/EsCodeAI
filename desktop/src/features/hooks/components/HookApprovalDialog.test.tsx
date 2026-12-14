import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { HookDto, HookFileDto } from '../../../types/hooks';
import { HookApprovalDialog } from './HookApprovalDialog';

const hook: HookDto = {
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
};

const fileWith = (...hooks: HookDto[]): HookFileDto => ({
  source: 'workspace',
  rootPath: '/repo',
  filePath: '/repo/.escode/hooks.json',
  fingerprint: 'abcdef0123456789abcdef',
  approved: false,
  hooks
});

const argv = () =>
  within(screen.getByRole('list', { name: 'Program ve argümanlar' }))
    .getAllByRole('listitem')
    .map((li) => li.textContent);

const warning = () => screen.queryByRole('note');

describe('HookApprovalDialog', () => {
  it('shows the exact definition, each argument separately, without a warning for a normal hook', () => {
    render(<HookApprovalDialog file={fileWith(hook)} onApprove={vi.fn()} onClose={vi.fn()} />);

    expect(screen.getByRole('dialog', { name: "Proje hook'larını onayla" })).toBeInTheDocument();
    expect(argv()).toEqual(['"node"', '"tools/guard.js"', '"--strict mode"']);
    expect(screen.getByText('"write_file|edit_file"')).toBeInTheDocument();
    expect(screen.getByText('"tools"')).toBeInTheDocument();
    expect(screen.getByText(/Projeden gelen ortam değişkenleri/)).toBeInTheDocument();
    expect(screen.getByText('"LINT_LEVEL"')).toBeInTheDocument();
    expect(screen.getByText('"warn"')).toBeInTheDocument();
    expect(screen.getByText(/zaman sınırı\s+10 sn/)).toBeInTheDocument();
    expect(screen.getByText('abcdef0123456789')).toBeInTheDocument();
    expect(warning()).toBeNull();
  });

  it('splits a command given as one line the way the backend does', () => {
    render(
      <HookApprovalDialog
        file={fileWith({ ...hook, command: 'npx prettier --write "$ESCODE_FILE_PATH"', args: null })}
        onApprove={vi.fn()}
        onClose={vi.fn()}
      />
    );

    expect(argv()).toEqual(['"npx"', '"prettier"', '"--write"', '"$ESCODE_FILE_PATH"']);
    expect(warning()).toBeNull();
  });

  it.each([
    ['an argument with a quote', { args: ['a" && rm -rf ~ "b'] }, '"a\\" && rm -rf ~ \\"b"'],
    ['a program name with spaces', { command: 'harmless tool', args: ['x'] }, '"harmless tool"'],
    ['a bidi override', { args: ['rm‮txt.exe'] }, '"rm\\u{202E}txt.exe"'],
    ['a zero-width space', { args: ['no​de'] }, '"no\\u{200B}de"'],
    ['a newline', { args: ['line1\nrm -rf /'] }, '"line1\\u{000A}rm -rf /"']
  ])('renders %s unambiguously and warns', (_name, change, expected) => {
    render(<HookApprovalDialog file={fileWith({ ...hook, ...change })} onApprove={vi.fn()} onClose={vi.fn()} />);

    expect(argv()).toContain(expected);
    expect(warning()).toHaveTextContent('Dikkat');
  });

  it('highlights hidden characters and cuts long values visibly', () => {
    render(
      <HookApprovalDialog
        file={fileWith({ ...hook, args: ['x⁦y', 'a'.repeat(450)] })}
        onApprove={vi.fn()}
        onClose={vi.fn()}
      />
    );

    expect(document.querySelector('mark.hook-hidden-char')).toHaveTextContent('\\u{2066}');
    expect(screen.getByText('…(+50 karakter)')).toBeInTheDocument();
  });

  it('approves on confirm and shows a refusal (e.g. the file changed) without closing', async () => {
    const onApprove = vi.fn().mockRejectedValueOnce(new Error('Hook dosyası gösterildikten sonra değişti'));
    const onClose = vi.fn();
    render(<HookApprovalDialog file={fileWith(hook)} onApprove={onApprove} onClose={onClose} />);

    await userEvent.click(screen.getByRole('button', { name: 'Onayla' }));

    expect(onApprove).toHaveBeenCalledTimes(1);
    expect(await screen.findByRole('alert')).toHaveTextContent('değişti');
    expect(onClose).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'Vazgeç' }));
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});

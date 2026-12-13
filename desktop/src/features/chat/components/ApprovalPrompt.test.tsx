import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { makeApproval } from '../../../test/factories';
import { ApprovalPrompt } from './ApprovalPrompt';

describe('ApprovalPrompt', () => {
  it('shows the command, the reason and the working directory', () => {
    render(
      <ApprovalPrompt
        approval={makeApproval({ command: 'rm -rf dist', reason: 'mutating command', workingDirectory: '/ws/app' })}
        onResolve={() => undefined}
      />
    );

    expect(screen.getByText('rm -rf dist')).toBeInTheDocument();
    expect(screen.getByText('mutating command')).toBeInTheDocument();
    expect(screen.getByText('/ws/app')).toBeInTheDocument();
  });

  it('calls onResolve("approve") when the command is approved', async () => {
    const onResolve = vi.fn();
    render(<ApprovalPrompt approval={makeApproval()} onResolve={onResolve} />);

    await userEvent.click(screen.getByRole('button', { name: /Çalıştır \(Onayla\)/ }));

    expect(onResolve).toHaveBeenCalledExactlyOnceWith('approve');
  });

  it('calls onResolve("reject") when the command is rejected', async () => {
    const onResolve = vi.fn();
    render(<ApprovalPrompt approval={makeApproval()} onResolve={onResolve} />);

    await userEvent.click(screen.getByRole('button', { name: /Reddet/ }));

    expect(onResolve).toHaveBeenCalledExactlyOnceWith('reject');
  });

  it('calls onResolve("allow_always") for the always-allow action', async () => {
    const onResolve = vi.fn();
    render(<ApprovalPrompt approval={makeApproval()} onResolve={onResolve} />);

    await userEvent.click(screen.getByText(/Her Zaman İzin Ver/));

    expect(onResolve).toHaveBeenCalledExactlyOnceWith('allow_always');
  });
});

import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { makeTool } from '../../../test/factories';
import { ToolCallCard } from './ToolCallCard';

describe('ToolCallCard', () => {
  it('shows a successful tool call with its duration', () => {
    const { container } = render(
      <ToolCallCard tool={makeTool({ success: true, durationMs: 120 })} expanded={false} onToggle={() => undefined} />
    );

    expect(screen.getByText('Reading')).toBeInTheDocument();
    expect(screen.getByText('src/app.ts')).toBeInTheDocument();
    expect(screen.getByText('120ms')).toBeInTheDocument();
    expect(container.firstElementChild).toHaveAttribute('data-status', 'success');
    expect(screen.queryByText(/Args:/)).not.toBeInTheDocument();
  });

  it('marks a failed tool call and shows its error output when expanded', () => {
    const tool = makeTool({
      toolName: 'run_terminal',
      argumentsJson: '{"command":"npm test"}',
      success: false,
      durationMs: 950,
      resultContent: 'exit code 1'
    });
    const { container } = render(<ToolCallCard tool={tool} expanded onToggle={() => undefined} />);

    expect(container.firstElementChild).toHaveAttribute('data-status', 'failed');
    expect(screen.getByText('Running')).toBeInTheDocument();
    expect(screen.getByText(/exit code 1/)).toBeInTheDocument();
  });

  it('labels a call that the tool broker blocked', () => {
    const { container } = render(
      <ToolCallCard tool={makeTool({ allowed: false, success: false })} expanded={false} onToggle={() => undefined} />
    );

    expect(screen.getByText('Blocked')).toBeInTheDocument();
    expect(container.firstElementChild).toHaveAttribute('data-status', 'blocked');
  });

  it('shows a placeholder while the call is still running', () => {
    render(<ToolCallCard tool={makeTool({ durationMs: 0 })} expanded={false} onToggle={() => undefined} />);
    expect(screen.getByText('...')).toBeInTheDocument();
  });

  it('toggles by mouse and keyboard', async () => {
    const onToggle = vi.fn();
    render(<ToolCallCard tool={makeTool()} expanded={false} onToggle={onToggle} />);

    const header = screen.getByRole('button');
    await userEvent.click(header);
    header.focus();
    await userEvent.keyboard('{Enter}');

    expect(onToggle).toHaveBeenCalledTimes(2);
  });

  it('describes a code_graph call by its query', () => {
    render(
      <ToolCallCard
        tool={makeTool({ toolName: 'code_graph', argumentsJson: '{"query":"payment","depth":3}' })}
        expanded={false}
        onToggle={() => undefined}
      />
    );

    expect(screen.getByText('Graphing')).toBeInTheDocument();
    expect(screen.getByText('payment')).toBeInTheDocument();
  });
});

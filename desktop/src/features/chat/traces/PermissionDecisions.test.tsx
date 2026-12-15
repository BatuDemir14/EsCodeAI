import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { makeTrace } from '../../../test/traceFixtures';
import type { ToolCallTrace } from '../../../types/traces';
import { TraceTimeline } from './TraceTimeline';

const terminalCall = (overrides: Partial<ToolCallTrace>): ToolCallTrace => ({
  callId: 'c9',
  name: 'run_terminal',
  modelCallIndex: 1,
  startOffsetMs: 1600,
  durationMs: 40,
  outcome: 'ok',
  decision: 'allowed',
  decidedBy: null,
  argumentsPreview: '{"command":"echo report > report.txt"}',
  resultPreview: 'ExitCode: 0',
  hooks: [],
  ...overrides
});

describe('Turn trace: permission decisions (issue #55)', () => {
  it('shows the permission mode and every decision with its verdict, decider and reason', async () => {
    const trace = makeTrace({
      permissionMode: 'auto',
      toolCalls: [
        terminalCall({
          permissions: [
            {
              mode: 'auto',
              action: 'terminal',
              subject: 'echo report > report.txt',
              verdict: 'allowed',
              decidedBy: 'evaluator',
              reason: 'İstek kapsamında ve güvenli: writes the report the user asked for.'
            }
          ]
        }),
        terminalCall({
          callId: 'c10',
          outcome: 'denied',
          decision: 'denied',
          decidedBy: 'destructive_command_guard',
          argumentsPreview: '{"command":"rm -rf src"}',
          permissions: [
            {
              mode: 'auto',
              action: 'terminal',
              subject: 'rm -rf src',
              verdict: 'asked',
              decidedBy: 'rules',
              reason: 'Silen, taşıyan ya da üzerine yazan komut (terminal-delete); her kipte her seferinde sorulur.'
            }
          ]
        })
      ]
    });

    render(<TraceTimeline trace={trace} />);

    expect(screen.getByTestId('trace-permission-mode')).toHaveTextContent('İzin kipi: Otomatik');
    const timeline = screen.getByRole('list', { name: 'Tur zaman çizelgesi' });
    expect(within(timeline).getByText(/izin: izin verildi/)).toBeInTheDocument();
    expect(within(timeline).getByText(/izin: soruldu/)).toBeInTheDocument();

    await userEvent.click(within(timeline).getAllByText('run_terminal')[1]);
    const decisions = within(timeline).getAllByRole('list', { name: 'İzin kararları' });
    const asked = decisions.find((d) => d.textContent?.includes('rm') || d.textContent?.includes('terminal-delete'));
    expect(asked).toHaveTextContent('soruldu (kurallar): Silen, taşıyan ya da üzerine yazan komut (terminal-delete)');
    expect(decisions[0]).toHaveTextContent('izin verildi (değerlendirici): İstek kapsamında ve güvenli');
  });

  it('older traces without permission data render as before', () => {
    render(<TraceTimeline trace={makeTrace()} />);

    expect(screen.queryByTestId('trace-permission-mode')).not.toBeInTheDocument();
    expect(screen.queryByRole('list', { name: 'İzin kararları' })).not.toBeInTheDocument();
  });
});

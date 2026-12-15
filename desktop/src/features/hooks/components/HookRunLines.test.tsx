import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { HookRunInfo } from '../../../types/hooks';
import { HookRunLines } from './HookRunLines';

const base: HookRunInfo = {
  event: 'PostToolUse',
  source: 'user',
  name: 'npx prettier --write $ESCODE_FILE_PATH',
  hookKey: 'k',
  toolName: 'write_file',
  outcome: 'ok',
  exitCode: 0,
  durationMs: 340,
  message: 'formatted',
  finishedAtUtc: '2026-12-14T10:00:00Z'
};

describe('HookRunLines', () => {
  it('renders nothing without runs', () => {
    const { container } = render(<HookRunLines runs={[]} />);
    expect(container).toBeEmptyDOMElement();
  });

  it('shows one line per run and the reason of a block as plain text', () => {
    render(
      <HookRunLines
        runs={[
          base,
          { ...base, event: 'PreToolUse', outcome: 'blocked', message: '<img src=x onerror=alert(1)> no writes here' }
        ]}
      />
    );

    expect(screen.getAllByRole('listitem')).toHaveLength(2);
    expect(screen.getByText(/Araç sonrası · write_file .* — tamam \(340 ms\)/)).toBeInTheDocument();
    expect(screen.queryByText('formatted')).not.toBeInTheDocument();
    expect(screen.getByText('<img src=x onerror=alert(1)> no writes here')).toBeInTheDocument();
    expect(document.querySelector('img')).toBeNull();
  });
});

import React from 'react';
import type { HookRunInfo } from '../../../types/hooks';
import { hookRunSummary } from '../hookLabels';

export interface HookRunLinesProps {
  runs: HookRunInfo[];
}

/**
 * The hooks that ran in the current turn, one line each (name, duration, outcome). A block, warning, timeout or
 * error also shows the hook's message; it is untrusted output and is rendered as plain text only.
 */
export const HookRunLines: React.FC<HookRunLinesProps> = ({ runs }) => {
  if (runs.length === 0) return null;
  return (
    <ul className="hook-run-lines" aria-label="Çalışan hook'lar">
      {runs.map((run, index) => (
        <li key={`${run.hookKey}-${index}`} className="hook-run-line" data-outcome={run.outcome}>
          <span className="hook-run-summary">{hookRunSummary(run)}</span>
          {run.outcome !== 'ok' && run.message ? <pre className="hook-run-message">{run.message}</pre> : null}
        </li>
      ))}
    </ul>
  );
};

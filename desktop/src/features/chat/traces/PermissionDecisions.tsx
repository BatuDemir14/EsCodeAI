import React from 'react';
import type { PermissionDecisionTrace } from '../../../types/permissions';
import { PERMISSION_DECIDER_LABEL, PERMISSION_VERDICT_LABEL } from '../permissionModes';

const VERDICT_COLOR: Record<string, string> = {
  allowed: 'var(--success, #4ade80)',
  asked: 'var(--warning, #fbbf24)',
  refused: 'var(--danger, #f87171)'
};

/** Decisions of the permission layer about one tool call (issue #55): verdict, who decided and why. */
export const PermissionDecisions: React.FC<{ decisions?: PermissionDecisionTrace[] }> = ({ decisions }) => {
  if (!decisions || decisions.length === 0) return null;
  return (
    <ul aria-label="İzin kararları" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
      {decisions.map((d, i) => (
        <li key={`${d.action}-${i}`} data-verdict={d.verdict}>
          <span style={{ color: VERDICT_COLOR[d.verdict] ?? 'inherit', fontWeight: 600 }}>
            {PERMISSION_VERDICT_LABEL[d.verdict] ?? d.verdict}
          </span>{' '}
          <span style={{ color: 'var(--text-muted)' }}>({PERMISSION_DECIDER_LABEL[d.decidedBy] ?? d.decidedBy})</span>
          {d.reason ? `: ${d.reason}` : ''}
        </li>
      ))}
    </ul>
  );
};

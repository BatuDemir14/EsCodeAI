import React from 'react';
import { Check, FileWarning, ShieldAlert, X } from 'lucide-react';
import type { GuardedApproval } from '../../../types/approvalGuard';
import type { TerminalApprovalDecision } from '../types';
import { GuardDetails } from './GuardDetails';

interface GuardApprovalCardProps {
  approval: GuardedApproval;
  onResolve: (decision: TerminalApprovalDecision) => void;
}

/**
 * Card for the guarded approvals of issue #52: an edit that touches protected content (`edit`) or a command that
 * deletes, moves or overwrites files (`delete`). Shows the rule that fired, the file or command, the changed lines
 * and, for recursive/wildcard deletions, a prominent warning. It can only be approved once: there is no session or
 * "always" option.
 */
export const GuardApprovalCard: React.FC<GuardApprovalCardProps> = ({ approval: req, onResolve }) => {
  const isEdit = req.kind === 'edit';
  return (
    <div
      data-testid="guard-approval"
      style={{
        background: '#1c1517',
        border: '1px solid rgba(239, 68, 68, 0.55)',
        borderRadius: 10,
        padding: '11px 13px',
        margin: '8px 0',
        display: 'flex',
        flexDirection: 'column',
        gap: 8,
        boxShadow: '0 8px 24px rgba(0, 0, 0, 0.35)'
      }}
    >
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
        <span
          style={{
            display: 'inline-flex',
            alignItems: 'center',
            gap: 6,
            fontSize: 12.5,
            fontWeight: 600,
            color: '#fca5a5'
          }}
        >
          {isEdit ? <FileWarning size={14} color="#f87171" /> : <ShieldAlert size={14} color="#f87171" />}
          {isEdit ? 'Korumalı Değişiklik Onayı Bekleniyor' : 'Silme / Üzerine Yazma Onayı Bekleniyor'}
        </span>
        <span className="chip" style={{ fontSize: 10.5, color: '#a1a1aa' }}>
          {req.reason}
        </span>
      </div>

      <div
        style={{
          background: '#101114',
          border: '1px solid rgba(255,255,255,0.08)',
          borderRadius: 7,
          padding: '8px 10px',
          fontFamily: 'var(--font-mono)',
          fontSize: 12,
          color: '#f4f4f5',
          whiteSpace: 'pre-wrap',
          wordBreak: 'break-all'
        }}
      >
        {isEdit ? `Dosya: ${req.guard?.path ?? req.command}` : req.command}
      </div>
      {!isEdit && req.workingDirectory && (
        <div style={{ fontSize: 11, color: '#8b8d97' }}>
          Klasör: <code>{req.workingDirectory}</code>
        </div>
      )}

      {req.guard && <GuardDetails guard={req.guard} />}

      <div style={{ fontSize: 11, color: '#a1a1aa' }}>Bu onay yalnızca bu tek işlem için geçerlidir.</div>
      <div style={{ display: 'flex', alignItems: 'center', gap: 7, flexWrap: 'wrap' }}>
        <button
          className="accept-all-pill"
          style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
          onClick={() => onResolve('approve')}
        >
          <Check size={12} /> Bir Kez Onayla
        </button>
        <button
          className="btn btn-danger"
          style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 10px' }}
          onClick={() => onResolve('reject')}
        >
          <X size={12} /> Reddet
        </button>
      </div>
    </div>
  );
};

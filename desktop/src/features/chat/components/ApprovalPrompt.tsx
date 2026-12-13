import React from 'react';
import { Check, Terminal, X, Zap } from 'lucide-react';
import type { PendingTerminalApproval } from '../../../types/api';
import type { TerminalApprovalDecision } from '../types';

interface ApprovalPromptProps {
  approval: PendingTerminalApproval;
  onResolve: (decision: TerminalApprovalDecision) => void;
}

/** Card asking the user to approve, always allow or reject a terminal command requested by the agent. */
export const ApprovalPrompt: React.FC<ApprovalPromptProps> = ({ approval: req, onResolve }) => (
  <div
    style={{
      background: '#191a1f',
      border: '1px solid rgba(234, 179, 8, 0.45)',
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
          color: '#fde047'
        }}
      >
        <Terminal size={14} color="#facc15" /> Terminal Komutu Onayı Bekleniyor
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
        overflowX: 'auto',
        whiteSpace: 'pre-wrap',
        wordBreak: 'break-all'
      }}
    >
      {req.command}
    </div>

    {req.workingDirectory && (
      <div style={{ fontSize: 11, color: '#8b8d97' }}>
        Klasör: <code>{req.workingDirectory}</code>
      </div>
    )}

    <div style={{ display: 'flex', alignItems: 'center', gap: 7, flexWrap: 'wrap', marginTop: 2 }}>
      <button
        className="accept-all-pill"
        style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
        onClick={() => onResolve('approve')}
      >
        <Check size={12} /> Çalıştır (Onayla)
      </button>

      <button
        className="btn"
        style={{
          display: 'inline-flex',
          alignItems: 'center',
          gap: 5,
          padding: '5px 10px',
          borderColor: 'rgba(59, 130, 246, 0.45)',
          color: '#93c5fd'
        }}
        title="Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
        aria-label="Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
        onClick={() => onResolve('allow_always')}
      >
        <Zap size={12} /> Her Zaman İzin Ver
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

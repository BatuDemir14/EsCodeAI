import React from 'react';
import { Check, Clock, Plug, Terminal, X, Zap } from 'lucide-react';
import type { PendingTerminalApproval } from '../../../types/api';
import type { TerminalApprovalDecision } from '../types';

interface ApprovalPromptProps {
  approval: PendingTerminalApproval;
  onResolve: (decision: TerminalApprovalDecision) => void;
}

/**
 * Card asking the user to approve, always allow or reject a terminal command or an MCP tool call requested by the
 * agent. MCP calls can also be allowed for the rest of the chat session.
 */
export const ApprovalPrompt: React.FC<ApprovalPromptProps> = ({ approval: req, onResolve }) => {
  const isMcp = req.kind === 'mcp';
  return (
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
          {isMcp ? <Plug size={14} color="#facc15" /> : <Terminal size={14} color="#facc15" />}
          {isMcp ? 'MCP Aracı Onayı Bekleniyor' : 'Terminal Komutu Onayı Bekleniyor'}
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
          {isMcp ? 'Sunucu' : 'Klasör'}: <code>{req.workingDirectory}</code>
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

        {isMcp && (
          <button
            className="btn"
            style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 10px' }}
            title="Bu sohbet oturumunda bu araç yeniden sorulmadan çalışır"
            onClick={() => onResolve('allow_session')}
          >
            <Clock size={12} /> Bu Oturumda İzin Ver
          </button>
        )}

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
          title={
            isMcp
              ? 'Bu MCP aracını her zaman sormadan çalıştırır (MCP panelinden geri alınabilir)'
              : "Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
          }
          aria-label={
            isMcp
              ? 'Bu MCP aracını her zaman sormadan çalıştırır (MCP panelinden geri alınabilir)'
              : "Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
          }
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
};

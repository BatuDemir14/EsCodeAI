import React from 'react';
import { Check, Clock, Globe, Plug, Terminal, X, Zap } from 'lucide-react';
import type { GuardedApproval } from '../../../types/approvalGuard';
import type { TerminalApprovalDecision } from '../types';
import { GuardApprovalCard } from './GuardApprovalCard';
import { GuardDetails } from './GuardDetails';

interface ApprovalPromptProps {
  approval: GuardedApproval;
  onResolve: (decision: TerminalApprovalDecision) => void;
}

const ALWAYS_TITLE = {
  mcp: 'Bu MCP aracını her zaman sormadan çalıştırır (MCP panelinden geri alınabilir)',
  web: 'Yalnızca bu ana makineyi her zaman sormadan okur (Ayarlar > Agents & Security bölümünden kaldırılabilir)',
  terminal: "Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
};

/**
 * Card asking the user to approve, always allow or reject a terminal command, an MCP tool call or a web page fetch
 * (`web_fetch` to a host not approved yet; the approval covers that exact host only) requested by the agent. MCP calls and web hosts can also be allowed for
 * the rest of the chat session. For a web fetch the full URL is shown, query string included: it is what the site
 * receives. Guarded approvals (issue #52: protected edits, deletions) use {@link GuardApprovalCard}; a terminal command
 * with database details shows them with the destructive keywords highlighted.
 */
export const ApprovalPrompt: React.FC<ApprovalPromptProps> = ({ approval: req, onResolve }) => {
  if (req.kind === 'edit' || req.kind === 'delete') return <GuardApprovalCard approval={req} onResolve={onResolve} />;
  const isMcp = req.kind === 'mcp';
  const isWeb = req.kind === 'web';
  const kind = isWeb ? 'web' : isMcp ? 'mcp' : 'terminal';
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
          {isWeb ? (
            <Globe size={14} color="#facc15" />
          ) : isMcp ? (
            <Plug size={14} color="#facc15" />
          ) : (
            <Terminal size={14} color="#facc15" />
          )}
          {isWeb
            ? 'Web Sayfası Okuma Onayı Bekleniyor'
            : isMcp
              ? 'MCP Aracı Onayı Bekleniyor'
              : 'Terminal Komutu Onayı Bekleniyor'}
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

      {req.guard && <GuardDetails guard={req.guard} />}

      {req.workingDirectory && (
        <div style={{ fontSize: 11, color: '#8b8d97' }}>
          {isWeb ? 'Yalnızca bu ana makine' : isMcp ? 'Sunucu' : 'Klasör'}: <code>{req.workingDirectory}</code>
        </div>
      )}

      <div style={{ display: 'flex', alignItems: 'center', gap: 7, flexWrap: 'wrap', marginTop: 2 }}>
        <button
          className="accept-all-pill"
          style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
          onClick={() => onResolve('approve')}
        >
          <Check size={12} /> {isWeb ? 'Bir Kez İzin Ver' : 'Çalıştır (Onayla)'}
        </button>

        {(isMcp || isWeb) && (
          <button
            className="btn"
            style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 10px' }}
            title={
              isWeb
                ? 'Bu sohbet oturumunda yalnızca bu ana makine yeniden sorulmadan okunur'
                : 'Bu sohbet oturumunda bu araç yeniden sorulmadan çalışır'
            }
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
          title={ALWAYS_TITLE[kind]}
          aria-label={ALWAYS_TITLE[kind]}
          onClick={() => onResolve('allow_always')}
        >
          <Zap size={12} /> {isWeb ? 'Bu Ana Makineye Her Zaman İzin Ver' : 'Her Zaman İzin Ver'}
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

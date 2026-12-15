import React from 'react';
import { AlertTriangle, ShieldCheck } from 'lucide-react';
import type { McpApprovalRequest } from '../../../types/mcp';

interface Props {
  approval: McpApprovalRequest;
  busy: boolean;
  onApprove: () => void;
}

const mono: React.CSSProperties = {
  fontFamily: 'var(--font-mono)',
  fontSize: 11,
  whiteSpace: 'pre-wrap',
  wordBreak: 'break-all'
};

/**
 * Approval card for a server defined by the workspace's .mcp.json (project content). Shows exactly what would run:
 * executable, arguments, environment and headers with their values (from the project). Any change asks again.
 */
export const McpWorkspaceApproval: React.FC<Props> = ({ approval, busy, onApprove }) => (
  <div
    style={{
      border: '1px solid rgba(234, 179, 8, 0.45)',
      borderRadius: 7,
      padding: '7px 9px',
      marginTop: 6,
      display: 'flex',
      flexDirection: 'column',
      gap: 4
    }}
  >
    <div style={{ fontSize: 11.5, fontWeight: 600, color: '#fde047' }}>
      Proje dosyası bu sunucuyu tanımlıyor ({approval.configPath}). Onaylarsanız aşağıdaki komut çalışır.
    </div>
    {approval.transport === 'stdio' ? (
      <>
        <div style={mono}>
          Komut: {approval.command} {approval.args.map((a) => JSON.stringify(a)).join(' ')}
        </div>
        <div style={mono}>Çalışacak dosya: {approval.resolvedExecutable}</div>
      </>
    ) : (
      <div style={mono}>Adres: {approval.url}</div>
    )}
    {approval.runsProjectFile && (
      <div style={{ color: '#f87171', fontSize: 11.5, display: 'flex', gap: 5, alignItems: 'center' }}>
        <AlertTriangle size={12} /> Bu komut projenin kendi dosyasını çalıştırır: proje koduna güvenmiyorsanız
        onaylamayın.
      </div>
    )}
    {[
      ...approval.env.map((v) => ({ ...v, kind: 'Ortam' })),
      ...approval.headers.map((v) => ({ ...v, kind: 'Başlık' }))
    ].map((v) => (
      <div key={`${v.kind}-${v.name}`} style={mono}>
        {v.kind}: {v.name} = {v.value} <span style={{ color: 'var(--text-muted)' }}>(projeden)</span>
      </div>
    ))}
    {approval.previousPoliciesReset && (
      <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
        Tanım değiştiği için bu sunucunun önceki araç izinleri sıfırlandı; tüm araçlar yeniden &quot;Sor&quot; olacak.
      </div>
    )}
    <button
      className="accept-all-pill"
      disabled={busy}
      style={{ alignSelf: 'flex-start', display: 'inline-flex', gap: 5, alignItems: 'center', padding: '4px 10px' }}
      onClick={onApprove}
    >
      <ShieldCheck size={12} /> Bu komutu onayla ve başlat
    </button>
  </div>
);

import React, { useState } from 'react';
import { FileText, RotateCw, Square, Trash2 } from 'lucide-react';
import type { McpServerStatus, McpToolInfo } from '../../../types/mcp';
import { useMcpStore } from '../store';
import { mcpStateLabel } from '../statusText';
import { McpWorkspaceApproval } from './McpWorkspaceApproval';

interface Props {
  status: McpServerStatus;
}

const ToolRow: React.FC<{ serverKey: string; tool: McpToolInfo; busy: boolean }> = ({ serverKey, tool, busy }) => {
  const setPolicy = useMcpStore.getState().setToolPolicy;
  return (
    <div style={{ borderTop: '1px solid rgba(255,255,255,0.05)', padding: '4px 0', fontSize: 11 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', gap: 6, alignItems: 'center' }}>
        <code title={tool.exposedName ?? undefined}>{tool.name}</code>
        {tool.skippedReason ? (
          <span style={{ color: '#f87171' }}>Kullanılmıyor</span>
        ) : (
          <span style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
            <select
              className="input-field"
              style={{ padding: '1px 4px', fontSize: 10.5, width: 'auto' }}
              aria-label={`${tool.name} onay ayarı`}
              disabled={busy}
              value={tool.approval}
              onChange={(e) =>
                setPolicy(serverKey, tool.name, {
                  approval: e.target.value === 'always' ? 'always' : 'ask',
                  readOnly: tool.readOnly
                })
              }
            >
              <option value="ask">Her çağrıda sor</option>
              <option value="always">Her zaman izin ver</option>
            </select>
            <label title="Yalnızca okuyan araç: Plan ve Ask modlarında da sunulur">
              <input
                type="checkbox"
                disabled={busy}
                checked={tool.readOnly}
                onChange={(e) =>
                  setPolicy(serverKey, tool.name, { approval: tool.approval, readOnly: e.target.checked })
                }
              />{' '}
              salt okunur
            </label>
          </span>
        )}
      </div>
      <div style={{ color: 'var(--text-secondary)', marginTop: 2 }}>{tool.skippedReason ?? tool.description}</div>
    </div>
  );
};

/** One server: state, error, tools with their approval settings, restart/stop, stderr log. */
export const McpServerCard: React.FC<Props> = ({ status }) => {
  const busyKey = useMcpStore((s) => s.busyKey);
  const log = useMcpStore((s) => s.logs[status.key]);
  const [showLog, setShowLog] = useState(false);
  const [showTools, setShowTools] = useState(false);
  const mcp = useMcpStore.getState();
  const busy = busyKey === status.key;
  const label = mcpStateLabel(status.state);

  const toggleLog = async () => {
    if (!showLog) await mcp.loadLog(status.key);
    setShowLog(!showLog);
  };

  return (
    <div className="tool-pill">
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 6 }}>
        <span>
          <strong>{status.name}</strong>{' '}
          <span style={{ color: 'var(--text-muted)', fontSize: 10.5 }}>
            {status.transport} · {status.source === 'workspace' ? 'proje' : 'kullanıcı'}
          </span>
        </span>
        <span style={{ color: label.color, fontSize: 11 }}>{label.text}</span>
      </div>
      {status.error && <div style={{ color: '#f87171', fontSize: 11, marginTop: 3 }}>{status.error}</div>}
      {status.approval && (
        <McpWorkspaceApproval
          approval={status.approval}
          busy={busy}
          onApprove={() => mcp.approve(status.key, status.approval!.fingerprint)}
        />
      )}
      <div style={{ display: 'flex', gap: 4, marginTop: 5, flexWrap: 'wrap' }}>
        {status.tools.length > 0 && (
          <button
            className="btn"
            style={{ padding: '1px 6px', fontSize: 10.5 }}
            onClick={() => setShowTools(!showTools)}
          >
            Araçlar ({status.tools.length})
          </button>
        )}
        {!status.approval && (
          <button
            className="btn"
            style={{ padding: '1px 6px', fontSize: 10.5 }}
            disabled={busy || !status.isEnabled}
            onClick={() => mcp.restart(status.key)}
          >
            <RotateCw size={10} /> Yeniden başlat
          </button>
        )}
        {status.state === 'Ready' && (
          <button
            className="btn"
            style={{ padding: '1px 6px', fontSize: 10.5 }}
            disabled={busy}
            onClick={() => mcp.stop(status.key)}
          >
            <Square size={10} /> Durdur
          </button>
        )}
        <button className="btn" style={{ padding: '1px 6px', fontSize: 10.5 }} onClick={toggleLog}>
          <FileText size={10} /> Günlük
        </button>
        {status.source === 'user' && (
          <button
            className="icon-btn"
            aria-label={`${status.name} sunucusunu sil`}
            disabled={busy}
            onClick={() => mcp.remove(status.key)}
          >
            <Trash2 size={11} />
          </button>
        )}
      </div>
      {showTools && status.tools.map((t) => <ToolRow key={t.name} serverKey={status.key} tool={t} busy={busy} />)}
      {showLog && (
        <pre
          style={{
            maxHeight: 160,
            overflow: 'auto',
            fontSize: 10.5,
            background: '#101114',
            padding: 6,
            borderRadius: 5,
            marginTop: 5,
            whiteSpace: 'pre-wrap'
          }}
        >
          {log && log.length > 0 ? log.join('\n') : 'Günlük boş.'}
        </pre>
      )}
    </div>
  );
};

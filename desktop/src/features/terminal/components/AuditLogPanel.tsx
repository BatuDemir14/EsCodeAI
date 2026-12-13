import React from 'react';
import { useWorkspaceStore } from '../../explorer/store';

/** Bottom-dock view of the tool broker audit log. */
export const AuditLogPanel: React.FC = () => {
  const auditLogs = useWorkspaceStore((s) => s.auditLogs);

  return (
    <div style={{ flex: 1, overflowY: 'auto', padding: 10, fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>
      {auditLogs.map((log) => (
        <div
          key={log.id}
          style={{ padding: '3px 0', borderBottom: '1px solid var(--border-subtle)', display: 'flex', gap: 10 }}
        >
          <span style={{ color: 'var(--text-muted)' }}>{new Date(log.timestampUtc).toLocaleTimeString()}</span>
          <span style={{ color: log.allowed ? 'var(--success)' : 'var(--danger)', fontWeight: 700 }}>
            {log.allowed ? 'ALLOW' : 'DENY'}
          </span>
          <span style={{ color: 'var(--accent)' }}>
            [{log.category}:{log.action}]
          </span>
          {log.modeId && <span style={{ color: 'var(--purple)' }}>({log.modeId})</span>}
          <span style={{ color: 'var(--text-secondary)' }}>{log.details}</span>
        </div>
      ))}
    </div>
  );
};

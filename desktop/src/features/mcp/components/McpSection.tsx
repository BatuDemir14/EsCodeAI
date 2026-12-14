import React, { useEffect } from 'react';
import { RefreshCw } from 'lucide-react';
import { useWorkspaceStore } from '../../explorer/store';
import { useMcpStore } from '../store';
import { McpServerCard } from './McpServerCard';
import { McpServerForm } from './McpServerForm';

/** MCP servers of the user and of the open workspace's .mcp.json, with their state and tools. */
export const McpSection: React.FC = () => {
  const statuses = useMcpStore((s) => s.statuses);
  const error = useMcpStore((s) => s.error);
  const workspaceId = useWorkspaceStore((s) => s.workspaceId);

  useEffect(() => {
    void useMcpStore.getState().load();
  }, [workspaceId]);

  return (
    <div>
      <div
        style={{
          fontSize: 11,
          fontWeight: 700,
          color: 'var(--text-muted)',
          marginBottom: 6,
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center'
        }}
      >
        MCP SUNUCULARI ({statuses.length})
        <button className="icon-btn" aria-label="MCP durumunu yenile" onClick={() => useMcpStore.getState().load()}>
          <RefreshCw size={11} />
        </button>
      </div>
      {error && <div style={{ color: '#f87171', fontSize: 11, marginBottom: 4 }}>{error}</div>}
      {statuses.map((s) => (
        <McpServerCard key={s.key} status={s} />
      ))}
      <McpServerForm />
    </div>
  );
};

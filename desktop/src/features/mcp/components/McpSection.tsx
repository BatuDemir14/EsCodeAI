import React, { useEffect, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { CustomizeSection } from '../../customize/components/CustomizeSection';
import { useWorkspaceStore } from '../../explorer/store';
import { useMcpStore } from '../store';
import { McpServerCard } from './McpServerCard';
import { McpServerForm } from './McpServerForm';

/** MCP servers of the user and of the open workspace's .mcp.json, with their state and tools. */
export const McpSection: React.FC = () => {
  const statuses = useMcpStore((s) => s.statuses);
  const error = useMcpStore((s) => s.error);
  const workspaceId = useWorkspaceStore((s) => s.workspaceId);
  const [adding, setAdding] = useState(false);

  useEffect(() => {
    void useMcpStore.getState().load();
  }, [workspaceId]);

  return (
    <CustomizeSection
      title="MCP sunucuları"
      count={statuses.length}
      addLabel="Yeni MCP sunucusu"
      onAdd={() => setAdding((v) => !v)}
      emptyText="MCP sunucusu yok."
      defaultOpen={false}
      actions={
        <button className="icon-btn" aria-label="MCP durumunu yenile" onClick={() => useMcpStore.getState().load()}>
          <RefreshCw size={11} />
        </button>
      }
    >
      {error && <div className="cz-form-error">{error}</div>}
      {adding && <McpServerForm />}
      {statuses.map((s) => (
        <McpServerCard key={s.key} status={s} />
      ))}
    </CustomizeSection>
  );
};

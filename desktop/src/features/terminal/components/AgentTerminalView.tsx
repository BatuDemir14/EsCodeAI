import React from 'react';
import { useAgentTerminalStore } from '../agentTerminalStore';

const STATUS_LABEL = { running: 'çalışıyor', success: 'tamamlandı', failed: 'hata', blocked: 'engellendi' } as const;

/**
 * Read-only view of the commands the agent ran through its `run_terminal` tool (backend process service and
 * approval flow). Nothing can be typed here and it is not connected to the user's shell sessions.
 */
export const AgentTerminalView: React.FC<{ onSelectText: (text: string) => void }> = ({ onSelectText }) => {
  const entries = useAgentTerminalStore((s) => s.entries);

  return (
    // Tracks the mouse text selection for "Add to Chat", like the single-command panel.
    // eslint-disable-next-line jsx-a11y/no-static-element-interactions
    <div
      className="terminal-output agent-terminal"
      aria-label="Ajan terminal çıktısı (salt okunur)"
      onMouseUp={() => onSelectText(window.getSelection()?.toString().trim() ?? '')}
    >
      {entries.length === 0 ? (
        <div className="agent-terminal-empty">
          Ajanın çalıştırdığı terminal komutları burada salt okunur olarak görünür. Henüz komut yok.
        </div>
      ) : (
        entries.map((entry) => (
          <div key={entry.callId} className="agent-terminal-entry">
            <div className="agent-terminal-command">
              <span aria-hidden="true">$ </span>
              {entry.command || '(komut okunamadı)'}
              <span className={`agent-terminal-status ${entry.status}`}> [{STATUS_LABEL[entry.status]}]</span>
            </div>
            {entry.output && <div>{entry.output}</div>}
          </div>
        ))
      )}
    </div>
  );
};

import React, { useEffect, useRef, useState } from 'react';
import { Square } from 'lucide-react';
import { terminalLabels } from '../../../shared/helpers/platform';
import { useWorkspaceStore } from '../../explorer/store';
import { selectActiveTerminal, useTerminalStore } from '../store';

/** Output view and command line of the active terminal instance. */
export const TerminalPanel: React.FC<{ onSelectText: (text: string) => void }> = ({ onSelectText }) => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const activeTerm = useTerminalStore(selectActiveTerminal);
  const cmdHistory = useTerminalStore((s) => s.cmdHistory);
  const terminal = useTerminalStore.getState();
  const [terminalCmd, setTerminalCmd] = useState('');
  const [historyIdx, setHistoryIdx] = useState(-1);
  const terminalOutputRef = useRef<HTMLDivElement>(null);
  const runningCmd = activeTerm?.running ?? false;
  const output = activeTerm?.output ?? '';
  const setSelectedTerminalText = onSelectText;
  const labels = terminalLabels();

  useEffect(() => {
    const el = terminalOutputRef.current;
    if (el) el.scrollTop = el.scrollHeight;
  }, [output]);

  const handleTerminalSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const cmd = terminalCmd.trim();
    if (!cmd || runningCmd || !activeTerm) return;
    setHistoryIdx(-1);
    setTerminalCmd('');
    void terminal.runCommand(cmd);
  };

  return (
    <>
      {/* Tracks the mouse text selection for "Add to Chat"; there is no keyboard equivalent to offer here. */}
      {/* eslint-disable-next-line jsx-a11y/no-static-element-interactions */}
      <div
        ref={terminalOutputRef}
        className="terminal-output"
        style={{ whiteSpace: 'pre-wrap' }}
        onMouseUp={() => {
          const sel = window.getSelection()?.toString().trim() ?? '';
          setSelectedTerminalText(sel);
        }}
      >
        {activeTerm?.output ||
          `${labels.banner} (${activeTerm?.name})\nWorkspace: ${activeTerm?.rootPath ?? (workspacePath || '(none)')}\n`}
      </div>
      <form className="terminal-input-row" onSubmit={handleTerminalSubmit}>
        <span style={{ fontFamily: 'var(--font-mono)', color: 'var(--accent)', fontWeight: 700 }}>{labels.prompt}</span>
        <input
          className="input-field"
          style={{ flex: 1, fontFamily: 'var(--font-mono)', background: 'transparent', border: 'none' }}
          placeholder={labels.inputHint}
          value={terminalCmd}
          onChange={(e) => setTerminalCmd(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'ArrowUp') {
              if (cmdHistory.length === 0) return;
              e.preventDefault();
              const nextIdx = historyIdx === -1 ? cmdHistory.length - 1 : Math.max(0, historyIdx - 1);
              setHistoryIdx(nextIdx);
              setTerminalCmd(cmdHistory[nextIdx]);
            } else if (e.key === 'ArrowDown') {
              if (historyIdx === -1) return;
              e.preventDefault();
              if (historyIdx >= cmdHistory.length - 1) {
                setHistoryIdx(-1);
                setTerminalCmd('');
              } else {
                const nextIdx = historyIdx + 1;
                setHistoryIdx(nextIdx);
                setTerminalCmd(cmdHistory[nextIdx]);
              }
            }
          }}
          disabled={runningCmd}
        />
        {runningCmd ? (
          <button
            type="button"
            className="btn btn-danger"
            style={{ padding: '3px 10px', display: 'inline-flex', alignItems: 'center', gap: 4 }}
            onClick={terminal.stopActive}
            title="Çalışan komutu durdur"
            aria-label="Çalışan komutu durdur"
          >
            <Square size={10} fill="currentColor" /> Durdur
          </button>
        ) : (
          <button type="submit" className="btn btn-primary" style={{ padding: '3px 10px' }}>
            Run
          </button>
        )}
      </form>
    </>
  );
};

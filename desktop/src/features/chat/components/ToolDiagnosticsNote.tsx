import React, { useState } from 'react';
import { ChevronDown, ChevronRight, CircleCheck, CircleX, TriangleAlert } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import type { ToolExecutionRecord } from '../../../types/api';
import { useEditorStore } from '../../editor/store';
import { diagnosticsSummaryText, parseToolDiagnostics } from '../toolDiagnostics';

/** Language-server diagnostics the agent received in a tool result: "Tanılar (2 hata)" with the lines. */
export const ToolDiagnosticsNote: React.FC<{ tool: ToolExecutionRecord }> = ({ tool }) => {
  const [open, setOpen] = useState(false);
  const diagnostics = parseToolDiagnostics(tool);
  if (!diagnostics) return null;

  if (diagnostics.clean) {
    return (
      <div className="tool-diagnostics tool-diagnostics-clean">
        <CircleCheck size={11} color="var(--success)" aria-hidden /> Tanılar: hata yok
      </div>
    );
  }

  const summary = `Tanılar (${diagnosticsSummaryText(diagnostics)})`;
  return (
    <div className="tool-diagnostics">
      <button type="button" className="tool-diagnostics-toggle" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        {open ? <ChevronDown size={11} /> : <ChevronRight size={11} />}
        {diagnostics.errors > 0 ? (
          <CircleX size={11} color="var(--danger)" aria-hidden />
        ) : (
          <TriangleAlert size={11} color="var(--warning)" aria-hidden />
        )}
        {summary}
      </button>
      {open && (
        <ul className="tool-diagnostics-list">
          {diagnostics.lines.map((l, i) => (
            <li key={i} data-severity={l.severity}>
              {l.address ? (
                <span
                  className="tool-diagnostics-location"
                  title="Dosyayı bu satırda aç"
                  {...pressable(() => void useEditorStore.getState().openFile(l.address, l.line))}
                >
                  {l.address}:{l.line}:{l.column}
                </span>
              ) : null}
              {l.severity === 'warning' && <span className="tool-diagnostics-severity">uyarı</span>}
              {l.code && <span className="tool-diagnostics-code">{l.code}</span>}
              <span>{l.message}</span>
            </li>
          ))}
          {diagnostics.hidden > 0 && <li className="tool-diagnostics-more">… {diagnostics.hidden} kayıt daha</li>}
        </ul>
      )}
    </div>
  );
};

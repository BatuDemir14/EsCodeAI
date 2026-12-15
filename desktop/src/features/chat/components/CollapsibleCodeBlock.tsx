import React, { useMemo, useState } from 'react';
import { Check, ChevronDown, ChevronRight, Code2, Copy } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';

/** Closed-by-default Code Block so code never dumps raw open lines in Chat */
export const CollapsibleCodeBlock: React.FC<{
  lang: string;
  code: string;
  streaming?: boolean;
  /** Without it there is no Apply button (the editor's Markdown preview has nothing to apply the code to). */
  onApplyCode?: (code: string) => void;
  defaultExpanded?: boolean;
}> = ({ lang, code, streaming, onApplyCode, defaultExpanded = false }) => {
  const [expanded, setExpanded] = useState(defaultExpanded);
  const [copied, setCopied] = useState(false);
  const lineCount = useMemo(() => Math.max(1, code.split('\n').length), [code]);

  return (
    <div className="code-block-wrap">
      <div className="code-block-head" {...pressable(() => setExpanded((v) => !v))}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          <Code2 size={13} color="#4da3ff" />
          <span style={{ fontWeight: 600, color: '#e4e4e7' }}>{lang || 'code'}</span>
          <span style={{ fontSize: 11, color: '#71717a' }}>
            · {lineCount} satır {streaming ? '(yazılıyor...)' : ''}
          </span>
        </div>

        <div style={{ display: 'flex', gap: 6 }} role="presentation" onClick={(e) => e.stopPropagation()}>
          <button
            className="icon-btn"
            style={{ fontSize: 11, gap: 3, padding: '2px 6px' }}
            onClick={() => {
              navigator.clipboard.writeText(code);
              setCopied(true);
              setTimeout(() => setCopied(false), 1400);
            }}
          >
            {copied ? <Check size={11} color="var(--success)" /> : <Copy size={11} />}
            {copied ? 'Copied' : 'Copy'}
          </button>
          {onApplyCode && (
            <button
              className="icon-btn"
              style={{ fontSize: 11, gap: 3, padding: '2px 6px', color: '#4da3ff' }}
              onClick={() => onApplyCode(code)}
            >
              Apply
            </button>
          )}
        </div>
      </div>
      {expanded && <pre className="code-block-pre">{code}</pre>}
    </div>
  );
};

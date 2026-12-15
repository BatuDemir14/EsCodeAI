import React from 'react';
import { AlertTriangle } from 'lucide-react';
import type { ApprovalGuardInfo } from '../../../types/approvalGuard';

const SQL_KEYWORDS = /\b(DELETE|DROP|TRUNCATE|ALTER|RENAME|GRANT|REVOKE|UPDATE|INSERT|MERGE|UPSERT|CREATE)\b/gi;

/** Shows text with destructive SQL keywords highlighted (issue #52). */
export const SqlHighlight: React.FC<{ text: string }> = ({ text }) => {
  const parts = text.split(SQL_KEYWORDS);
  return (
    <>
      {parts.map((part, i) =>
        i % 2 === 1 ? (
          <mark
            key={i}
            data-testid="sql-keyword"
            style={{ background: 'rgba(239, 68, 68, 0.3)', color: '#fecaca', padding: '0 2px' }}
          >
            {part}
          </mark>
        ) : (
          <React.Fragment key={i}>{part}</React.Fragment>
        )
      )}
    </>
  );
};

/** The warning, the rules that fired and the changed lines of a guarded approval. */
export const GuardDetails: React.FC<{ guard: ApprovalGuardInfo }> = ({ guard }) => (
  <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
    {guard.warning && (
      <div
        role="alert"
        style={{
          display: 'flex',
          gap: 6,
          alignItems: 'flex-start',
          background: 'rgba(239, 68, 68, 0.15)',
          border: '1px solid rgba(239, 68, 68, 0.6)',
          borderRadius: 7,
          padding: '7px 9px',
          color: '#fecaca',
          fontWeight: 600,
          fontSize: 12
        }}
      >
        <AlertTriangle size={14} color="#f87171" style={{ flexShrink: 0, marginTop: 1 }} />
        {guard.warning}
      </div>
    )}
    <div style={{ fontSize: 11.5, color: '#d4d4d8' }}>
      <div style={{ fontWeight: 600, marginBottom: 3 }}>Devreye giren kural:</div>
      <ul style={{ margin: 0, paddingLeft: 16 }}>
        {guard.rules.map((rule) => (
          <li key={rule.rule} data-rule={rule.rule}>
            {rule.text}
            {rule.details.length > 0 && (
              <ul
                style={{
                  margin: '2px 0',
                  paddingLeft: 14,
                  color: '#a1a1aa',
                  fontFamily: 'var(--font-mono)',
                  fontSize: 11
                }}
              >
                {rule.details.map((detail) => (
                  <li key={detail}>
                    <SqlHighlight text={detail} />
                  </li>
                ))}
              </ul>
            )}
          </li>
        ))}
      </ul>
    </div>
    {guard.changedLines.length > 0 && (
      <pre
        aria-label="Değişen satırlar"
        style={{
          margin: 0,
          maxHeight: 220,
          overflow: 'auto',
          background: '#101114',
          border: '1px solid rgba(255,255,255,0.08)',
          borderRadius: 7,
          padding: '6px 8px',
          fontSize: 11.5
        }}
      >
        {guard.changedLines.map((line, i) => (
          <div
            key={i}
            style={{ color: line.startsWith('-') ? '#fca5a5' : line.startsWith('+') ? '#86efac' : '#d4d4d8' }}
          >
            {line}
          </div>
        ))}
      </pre>
    )}
  </div>
);

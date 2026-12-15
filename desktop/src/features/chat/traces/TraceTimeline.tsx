import React, { useMemo, useState } from 'react';
import type { ModelCallTrace, ToolCallTrace, TurnTraceEvent, TurnTraceRecord } from '../../../types/traces';
import { describeTurnStop } from '../turnStop';
import { PERMISSION_MODE_LABEL, PERMISSION_VERDICT_LABEL, normalizePermissionMode } from '../permissionModes';
import { PermissionDecisions } from './PermissionDecisions';
import {
  CALL_OUTCOME_LABEL,
  DECIDED_BY_LABEL,
  EVENT_LABEL,
  TURN_OUTCOME_LABEL,
  buildTimeline,
  formatCost,
  formatMs,
  formatTokens
} from './traceFormat';

/** Rows rendered at first; long turns render more on request so opening the panel stays instant. */
export const TIMELINE_PAGE = 150;

const muted: React.CSSProperties = { color: 'var(--text-muted)' };
const rowStyle: React.CSSProperties = {
  display: 'grid',
  gridTemplateColumns: '64px 1fr',
  gap: 8,
  padding: '4px 0',
  borderBottom: '1px solid var(--border-subtle, rgba(255,255,255,0.06))'
};

const ModelRow: React.FC<{ call: ModelCallTrace }> = ({ call }) => (
  <div>
    <div>
      <strong>Model #{call.index + 1}</strong>{' '}
      <span style={muted}>({call.kind === 'follow_up' ? 'kapanış' : 'tur'})</span> {call.modelId} ·{' '}
      {formatMs(call.durationMs)}
      {call.firstByteMs !== null && call.firstByteMs !== undefined && (
        <span style={muted}> · ilk bayt {formatMs(call.firstByteMs)}</span>
      )}{' '}
      · <span data-outcome={call.outcome}>{CALL_OUTCOME_LABEL[call.outcome] ?? call.outcome}</span>
    </div>
    <div style={muted}>
      {formatTokens(call.promptTokens)} giriş + {formatTokens(call.completionTokens)} çıkış token
      {call.tokensEstimated ? ' (tahmini)' : ''} · önbellek {formatTokens(call.cacheReadTokens)} okuma /{' '}
      {formatTokens(call.cacheWriteTokens)} yazma · {formatCost(call.estimatedCostUsd)}
    </div>
    {call.retries.length > 0 && (
      <div>
        {call.retries.length} yeniden deneme:{' '}
        {call.retries
          .map((r) => `${r.errorKind} (deneme ${r.attempt}/${r.maxAttempts}, ${r.delaySeconds} sn)`)
          .join(', ')}
      </div>
    )}
    {call.fallbacks.length > 0 && <div>Geri dönüş: {call.fallbacks.join(', ')}</div>}
    {call.errorMessage && (
      <div role="note" style={{ color: 'var(--danger, #f87171)', whiteSpace: 'pre-wrap' }}>
        {call.errorKind}: {call.errorMessage}
      </div>
    )}
  </div>
);

const ToolRow: React.FC<{ tool: ToolCallTrace }> = ({ tool }) => {
  const lastPermission = tool.permissions?.[tool.permissions.length - 1];
  return (
    <details>
      <summary>
        <strong>{tool.name}</strong> · {formatMs(tool.durationMs)} ·{' '}
        <span
          data-outcome={tool.outcome}
          style={tool.outcome === 'ok' ? undefined : { color: 'var(--danger, #f87171)' }}
        >
          {CALL_OUTCOME_LABEL[tool.outcome] ?? tool.outcome}
        </span>
        {tool.decidedBy && <span> · karar: {DECIDED_BY_LABEL[tool.decidedBy] ?? tool.decidedBy}</span>}
        {lastPermission && (
          <span> · izin: {PERMISSION_VERDICT_LABEL[lastPermission.verdict] ?? lastPermission.verdict}</span>
        )}
        {tool.hooks.length > 0 && <span style={muted}> · {tool.hooks.length} hook</span>}
      </summary>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 4 }}>
        <PermissionDecisions decisions={tool.permissions} />
        <div>
          <span style={muted}>Argümanlar:</span>{' '}
          <code style={{ overflowWrap: 'anywhere' }}>{tool.argumentsPreview}</code>
        </div>
        <div style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>
          <span style={muted}>Sonuç:</span> {tool.resultPreview}
        </div>
        {tool.hooks.map((h, i) => (
          <div key={`${h.hookKey}-${i}`} style={muted}>
            {h.event} · {h.name}: {h.outcome} ({formatMs(h.durationMs)})
          </div>
        ))}
      </div>
    </details>
  );
};

const EventRow: React.FC<{ event: TurnTraceEvent }> = ({ event }) => (
  <div style={event.type === 'error' ? { color: 'var(--danger, #f87171)' } : muted}>
    {EVENT_LABEL[event.type] ?? event.type}
    {event.text ? `: ${event.type === 'stop' ? (describeTurnStop(event.text)?.title ?? event.text) : event.text}` : ''}
  </div>
);

/** The "Tur izi" tab: a summary line and every model call, tool call and event of the turn in order. */
export const TraceTimeline: React.FC<{ trace: TurnTraceRecord }> = ({ trace }) => {
  const rows = useMemo(() => buildTimeline(trace), [trace]);
  const [visible, setVisible] = useState(TIMELINE_PAGE);
  const denied = trace.toolCalls.filter((t) => t.outcome === 'denied').length;
  const retries = trace.modelCalls.reduce((n, c) => n + c.retries.length, 0);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 6, fontSize: 12 }}>
      <div data-testid="trace-summary" style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
        <span>
          <strong>{TURN_OUTCOME_LABEL[trace.outcome] ?? trace.outcome}</strong>
          {trace.stopReason ? ` · ${describeTurnStop(trace.stopReason)?.title ?? trace.stopReason}` : ''}
        </span>
        <span>{formatMs(trace.durationMs)}</span>
        {trace.permissionMode && (
          <span data-testid="trace-permission-mode">
            İzin kipi: {PERMISSION_MODE_LABEL[normalizePermissionMode(trace.permissionMode)]}
          </span>
        )}
        <span>
          {trace.modelCalls.length} model · {trace.toolCalls.length} araç
          {denied > 0 ? ` (${denied} reddedildi)` : ''}
          {retries > 0 ? ` · ${retries} yeniden deneme` : ''}
        </span>
        <span>
          {formatTokens(trace.promptTokens)} + {formatTokens(trace.completionTokens)} token ·{' '}
          {formatCost(trace.estimatedCostUsd)}
        </span>
      </div>
      {trace.errorMessage && (
        <div role="alert" style={{ color: 'var(--danger, #f87171)' }}>
          {trace.errorKind}: {trace.errorMessage}
        </div>
      )}
      <ol aria-label="Tur zaman çizelgesi" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {rows.slice(0, visible).map((row, i) => (
          <li key={`${row.kind}-${i}`} style={rowStyle} data-kind={row.kind}>
            <span style={muted}>+{formatMs(row.offset)}</span>
            {row.kind === 'model' && <ModelRow call={row.call} />}
            {row.kind === 'tool' && <ToolRow tool={row.tool} />}
            {row.kind === 'event' && <EventRow event={row.event} />}
          </li>
        ))}
      </ol>
      {rows.length > visible && (
        <button className="btn" onClick={() => setVisible((v) => v + TIMELINE_PAGE)}>
          Daha fazla göster ({rows.length - visible} satır kaldı)
        </button>
      )}
    </div>
  );
};

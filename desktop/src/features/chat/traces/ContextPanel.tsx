import React, { useState } from 'react';
import type { TurnTraceRecord } from '../../../types/traces';
import { COMPONENT_COLOR, COMPONENT_LABEL, formatTokens, measuredCalls, percent } from './traceFormat';

/**
 * The "Bağlam" tab: what one model request of the turn carried, as a stacked bar (cacheable parts first, then
 * the parts of this turn) and a table, with the share of the model's context window it used.
 */
export const ContextPanel: React.FC<{ trace: TurnTraceRecord }> = ({ trace }) => {
  const calls = measuredCalls(trace);
  const [selected, setSelected] = useState(0);
  if (calls.length === 0) {
    return <div style={{ fontSize: 12 }}>Bu tur için bağlam dağılımı kaydedilmemiş.</div>;
  }
  const call = calls[Math.min(selected, calls.length - 1)];
  const ctx = call.context;
  const ordered = [...ctx.components].sort((a, b) => Number(b.cacheable) - Number(a.cacheable));

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8, fontSize: 12 }}>
      {calls.length > 1 && (
        <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
          Model çağrısı
          <select
            className="select-field"
            aria-label="Model çağrısı"
            value={selected}
            onChange={(e) => setSelected(Number(e.target.value))}
          >
            {calls.map((c, i) => (
              <option key={c.index} value={i}>
                #{c.index + 1} · {formatTokens(c.context.totalTokens)} token
              </option>
            ))}
          </select>
        </label>
      )}

      <div data-testid="context-totals">
        <strong>{formatTokens(ctx.totalTokens)} token</strong> · bağlam penceresinin %
        {percent(ctx.totalTokens, ctx.contextLimitTokens)}'i ({formatTokens(ctx.contextLimitTokens)} sınır)
        {ctx.reportedTokens ? ' · sağlayıcının bildirdiği toplama göre ölçeklendi' : ' · tahmini'}
      </div>
      <div>
        Önbelleklenebilir: {formatTokens(ctx.cacheableTokens)} (%{percent(ctx.cacheableTokens, ctx.totalTokens)}) · Tura
        özgü: {formatTokens(ctx.perTurnTokens)} (%{percent(ctx.perTurnTokens, ctx.totalTokens)})
        {call.cacheReadTokens > 0 && ` · önbellekten okunan: ${formatTokens(call.cacheReadTokens)}`}
      </div>

      <div
        role="img"
        aria-label={`Bağlam dağılımı: ${ordered.map((c) => `${COMPONENT_LABEL[c.key] ?? c.key} ${formatTokens(c.tokens)}`).join(', ')}`}
        style={{
          display: 'flex',
          height: 14,
          borderRadius: 4,
          overflow: 'hidden',
          background: 'var(--bg-elevated, #222)'
        }}
      >
        {ordered.map((c) => (
          <div
            key={c.key}
            title={`${COMPONENT_LABEL[c.key] ?? c.key}: ${formatTokens(c.tokens)}`}
            style={{
              width: `${(c.tokens / Math.max(1, ctx.contextLimitTokens)) * 100}%`,
              minWidth: c.tokens > 0 ? 2 : 0,
              background: COMPONENT_COLOR[c.key] ?? '#888',
              opacity: c.cacheable ? 1 : 0.75
            }}
          />
        ))}
      </div>

      <table style={{ width: '100%', borderCollapse: 'collapse' }}>
        <thead>
          <tr style={{ textAlign: 'left' }}>
            <th scope="col">Bileşen</th>
            <th scope="col" style={{ textAlign: 'right' }}>
              Token
            </th>
            <th scope="col" style={{ textAlign: 'right' }}>
              Pay
            </th>
            <th scope="col">Tür</th>
          </tr>
        </thead>
        <tbody>
          {ordered.map((c) => (
            <tr key={c.key} data-key={c.key}>
              <td>
                <span
                  aria-hidden="true"
                  style={{
                    display: 'inline-block',
                    width: 8,
                    height: 8,
                    marginRight: 6,
                    background: COMPONENT_COLOR[c.key] ?? '#888'
                  }}
                />
                {COMPONENT_LABEL[c.key] ?? c.key}
              </td>
              <td style={{ textAlign: 'right' }}>{formatTokens(c.tokens)}</td>
              <td style={{ textAlign: 'right' }}>%{percent(c.tokens, ctx.totalTokens)}</td>
              <td>{c.cacheable ? 'önbelleklenebilir' : 'tura özgü'}</td>
            </tr>
          ))}
        </tbody>
      </table>

      {Object.keys(ctx.hashes).length > 0 && (
        <details>
          <summary>Özetler (önbellek kaçırmalarını ayıklamak için)</summary>
          <ul style={{ margin: 0, paddingLeft: 16 }}>
            {Object.entries(ctx.hashes).map(([k, v]) => (
              <li key={k}>
                {k}: <code>{v}</code>
              </li>
            ))}
          </ul>
        </details>
      )}
      <div style={{ color: 'var(--text-muted)' }}>
        İstemin tam metni saklanmaz; yalnızca token sayıları ve özetler tutulur.
        {call.requestTextStored
          ? ' Bu çağrı için tam istek metni hata ayıklama ayarı açık olduğu için kaydedildi.'
          : ''}
      </div>
    </div>
  );
};

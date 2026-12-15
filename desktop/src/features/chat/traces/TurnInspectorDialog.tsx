import React, { useEffect, useId, useRef, useState } from 'react';
import { X } from 'lucide-react';
import { tracesApi } from '../../../services/tracesApi';
import type { TurnTraceRecord } from '../../../types/traces';
import { ContextPanel } from './ContextPanel';
import { TraceTimeline } from './TraceTimeline';

export type InspectorTab = 'trace' | 'context';

const TABS: { id: InspectorTab; label: string }[] = [
  { id: 'trace', label: 'Tur izi' },
  { id: 'context', label: 'Bağlam' }
];

type LoadState =
  | { status: 'loading' }
  | { status: 'missing' }
  | { status: 'error'; message: string }
  | { status: 'ready'; trace: TurnTraceRecord };

interface Props {
  messageId: string;
  initialTab: InspectorTab;
  onClose: () => void;
}

/** Shows what the agent did in the turn behind an assistant message: its trace and what went to the model. */
export const TurnInspectorDialog: React.FC<Props> = ({ messageId, initialTab, onClose }) => {
  const [tab, setTab] = useState<InspectorTab>(initialTab);
  const [state, setState] = useState<LoadState>({ status: 'loading' });
  const closeRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const panelId = useId();

  useEffect(() => {
    let alive = true;
    setState({ status: 'loading' });
    tracesApi
      .getMessageTrace(messageId)
      .then((trace) => alive && setState(trace ? { status: 'ready', trace } : { status: 'missing' }))
      .catch(
        (e: unknown) => alive && setState({ status: 'error', message: e instanceof Error ? e.message : String(e) })
      );
    return () => {
      alive = false;
    };
  }, [messageId]);

  useEffect(() => {
    closeRef.current?.focus();
  }, []);

  /** Arrow keys move between the two tabs (and the focus with them), as in a native tab strip. */
  const onTabKey = (e: React.KeyboardEvent<HTMLButtonElement>) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
    e.preventDefault();
    const next: InspectorTab = tab === 'trace' ? 'context' : 'trace';
    setTab(next);
    e.currentTarget.parentElement?.querySelector<HTMLButtonElement>(`[data-tab="${next}"]`)?.focus();
  };

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.stopPropagation();
          onClose();
        }
      }}
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        className="setting-card"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        style={{
          width: 680,
          maxHeight: '82vh',
          display: 'flex',
          flexDirection: 'column',
          background: 'var(--bg-surface)'
        }}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 15 }}>
            Tur ayrıntıları
          </strong>
          <button ref={closeRef} className="icon-btn" aria-label="Kapat" onClick={onClose}>
            <X size={16} />
          </button>
        </div>
        <div role="tablist" aria-label="Tur ayrıntıları" style={{ display: 'flex', gap: 4, marginBottom: 8 }}>
          {TABS.map((t) => (
            <button
              key={t.id}
              role="tab"
              className={tab === t.id ? 'btn btn-primary' : 'btn'}
              aria-selected={tab === t.id}
              aria-controls={panelId}
              tabIndex={tab === t.id ? 0 : -1}
              data-tab={t.id}
              onKeyDown={onTabKey}
              onClick={() => setTab(t.id)}
            >
              {t.label}
            </button>
          ))}
        </div>
        <div
          id={panelId}
          role="tabpanel"
          aria-label={TABS.find((t) => t.id === tab)?.label}
          style={{ overflowY: 'auto' }}
        >
          {state.status === 'loading' && <div role="status">İz yükleniyor…</div>}
          {state.status === 'missing' && (
            <div role="status">
              Bu mesaj için kayıtlı tur izi yok (izler eklenmeden önceki bir tur ya da saklama süresi dolmuş olabilir).
            </div>
          )}
          {state.status === 'error' && <div role="alert">İz yüklenemedi: {state.message}</div>}
          {state.status === 'ready' &&
            (tab === 'trace' ? <TraceTimeline trace={state.trace} /> : <ContextPanel trace={state.trace} />)}
        </div>
      </div>
    </div>
  );
};

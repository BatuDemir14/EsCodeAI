import React, { useEffect, useState } from 'react';
import { Square } from 'lucide-react';
import type { CodeGraph } from '../types';
import { AnswerMarkdown } from './AnswerMarkdown';
import { nameHandles } from './answerView';
import type { CodeGraphAnswerLink, CodeGraphAskEntry } from './types';

export interface AskPendingProps {
  entry: CodeGraphAskEntry;
  graph: CodeGraph | null;
  onCancel: () => void;
  onOpen: (link: Pick<CodeGraphAnswerLink, 'nodeId' | 'path' | 'line'>) => void;
}

/** Seconds since `startedAt`, ticking once a second. */
function useElapsed(startedAt: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);
  return Math.max(0, Math.floor((now - startedAt) / 1000));
}

/** Looks like the JSON the prompt asks for: shown as progress, not as text. */
const isJsonSoFar = (text: string) => /^\s*(```(json)?\s*)?\{/.test(text);

/**
 * A question the model is answering: elapsed seconds, the model, a Cancel button that aborts the call, and the
 * answer as it arrives (markdown live; a JSON answer as a character count until it is complete).
 */
export const AskPending: React.FC<AskPendingProps> = ({ entry, graph, onCancel, onOpen }) => {
  const seconds = useElapsed(entry.startedAt);
  const text = entry.streamText;
  return (
    <div className="cg-ask-pending" role="status" aria-label="Model yanıtlıyor">
      <div className="cg-ask-pending-head">
        <span className="cg-ask-spinner" aria-hidden="true" />
        <span>
          Model yanıtlıyor… {seconds} sn{entry.modelLabel ? ` · ${entry.modelLabel}` : ''}
        </span>
        <button
          type="button"
          className="btn"
          title="Soruyu durdurur; modele giden istek iptal edilir."
          onClick={onCancel}
        >
          <Square size={11} aria-hidden="true" /> İptal
        </button>
      </div>
      {text &&
        (isJsonSoFar(text) ? (
          <div className="cg-ask-hint">Yapılandırılmış yanıt alınıyor… {text.length} karakter</div>
        ) : (
          <AnswerMarkdown text={nameHandles(text, entry.handles, graph)} graph={graph} live onOpen={onOpen} />
        ))}
    </div>
  );
};

import React, { useEffect, useRef } from 'react';
import { Eraser, MessageSquareShare, Send, Sparkles, X } from 'lucide-react';
import { useLayoutStore } from '../../../app/layoutStore';
import { useChatStore } from '../../chat/store';
import { buildModelOptions } from '../../chat/modelOptions';
import { useSettingsStore } from '../../settings/store';
import { openGraphNode, useCodeGraphStore } from '../store';
import { formatForChat, nodeLabel, statusAction } from './answerView';
import { AnswerMarkdown } from './AnswerMarkdown';
import { nameHandles } from './answerView';
import { AskPending } from './AskPending';
import { GraphAnswerCard } from './GraphAnswerCard';
import { askModel, useCodeGraphAskStore } from './store';
import type { CodeGraphAnswerLink, CodeGraphAskEntry } from './types';

export interface GraphAskPanelProps {
  /** Starts code index builds for the open roots ("İndeksle"). */
  onBuildIndexes: () => void;
}

/** Why a question failed and the button that fixes it. */
const AskError: React.FC<{ entry: CodeGraphAskEntry; onBuildIndexes: () => void }> = ({ entry, onBuildIndexes }) => {
  const response = entry.response!;
  const action = statusAction(response.status);
  return (
    <div className="cg-ask-error" role="alert">
      <div>{response.message ?? 'Soru yanıtlanamadı.'}</div>
      {action === 'index' && (
        <button type="button" className="btn btn-primary" onClick={onBuildIndexes}>
          İndeksle
        </button>
      )}
      {action === 'models' && (
        <button
          type="button"
          className="btn"
          onClick={() => {
            useCodeGraphStore.getState().closeView();
            useLayoutStore.getState().openSettings('models');
          }}
        >
          Model Studio&apos;yu aç
        </button>
      )}
    </div>
  );
};

/**
 * "Modele sor": ask the chosen model about the graph on screen ("Bu servis nereye bağlı, ne yapıyor?"). A file
 * picked in the drawing becomes the focus of the next question. Answers show as cards whose files are
 * highlighted in the drawing; follow-ups carry the last questions; "Sohbete aktar" copies the questions and
 * answers into the agent chat's composer. Read-only: nothing here writes files or runs commands.
 */
export const GraphAskPanel: React.FC<GraphAskPanelProps> = ({ onBuildIndexes }) => {
  const { question, selectedId, entries } = useCodeGraphAskStore();
  const { setQuestion, selectNode, setModel, ask, clear, closePanel, cancel, continueAnswer } =
    useCodeGraphAskStore.getState();
  const graph = useCodeGraphStore((s) => s.graph);
  const providers = useSettingsStore((s) => s.providers);
  useCodeGraphAskStore((s) => s.model); // re-render when the model changes
  useSettingsStore((s) => s.selectedModelId);
  const model = askModel();
  const options = buildModelOptions(providers);
  const pending = entries.some((e) => e.state === 'pending');
  const answered = entries.some((e) => e.response?.answer);
  const listEnd = useRef<HTMLDivElement>(null);

  useEffect(() => {
    listEnd.current?.scrollIntoView?.({ block: 'end' });
  }, [entries]);

  const open = (link: Pick<CodeGraphAnswerLink, 'nodeId' | 'path' | 'line'>) => {
    openGraphNode({ id: link.nodeId ?? link.path, path: link.path, line: link.line });
    useCodeGraphStore.getState().closeView();
  };
  const transfer = () => {
    useChatStore.getState().insertIntoPrompt(formatForChat(entries, graph));
    useCodeGraphStore.getState().closeView();
  };
  const submit = () => {
    if (!pending) void ask();
  };

  return (
    <aside className="cg-ask" aria-label="Modele sor">
      <div className="cg-ask-head">
        <Sparkles size={13} aria-hidden="true" />
        <h3>Modele sor</h3>
        <select
          className="input-field cg-ask-model"
          aria-label="Soru modeli"
          title="Sorunun gideceği model"
          value={`${model.providerId}::${model.modelId}`}
          onChange={(e) => {
            const [providerId, modelId] = e.target.value.split('::');
            if (providerId && modelId) setModel(providerId, modelId);
          }}
        >
          {!options.some((o) => o.providerId === model.providerId && o.modelId === model.modelId) && (
            <option value={`${model.providerId}::${model.modelId}`}>{model.modelId || 'Model seçilmedi'}</option>
          )}
          {options.map((o) => (
            <option key={`${o.providerId}::${o.modelId}`} value={`${o.providerId}::${o.modelId}`}>
              {o.providerName} · {o.label}
            </option>
          ))}
        </select>
        <button type="button" className="icon-btn" aria-label="Soru panelini kapat" onClick={closePanel}>
          <X size={14} />
        </button>
      </div>

      <div className="cg-ask-focus">
        {selectedId ? (
          <>
            <span>Seçili:</span>
            <strong title={selectedId}>{nodeLabel(graph, selectedId)}</strong>
            <button type="button" className="cg-link-btn" onClick={() => selectNode(null)}>
              Seçimi kaldır
            </button>
          </>
        ) : (
          <span>Odak için grafikte bir dosyaya tıklayın; seçim yoksa aramanın tamamı sorulur.</span>
        )}
      </div>

      <div className="cg-ask-entries" aria-live="polite">
        {entries.length === 0 && (
          <p className="cg-ask-hint">
            Grafikteki kod hakkında sorun: “Bu servis nereye bağlı, ne yapıyor?”, “Ödeme akışı hangi dosyalardan
            geçiyor?”. Yanıt yalnızca indeksten ve kaynak koddan üretilir; dosya yazılmaz, komut çalıştırılmaz.
          </p>
        )}
        {entries.map((entry) => (
          <React.Fragment key={entry.id}>
            <div className="cg-ask-question">
              {entry.focusId && <strong>{nodeLabel(graph, entry.focusId)}: </strong>}
              {entry.question}
            </div>
            {entry.state === 'pending' && <AskPending entry={entry} graph={graph} onCancel={cancel} onOpen={open} />}
            {entry.state === 'cancelled' && (
              <div className="cg-ask-cancelled">
                <div className="cg-ask-hint" role="status">
                  İptal edildi.
                </div>
                {entry.streamText && (
                  <AnswerMarkdown
                    text={nameHandles(entry.streamText, entry.handles, graph)}
                    graph={graph}
                    onOpen={open}
                  />
                )}
              </div>
            )}
            {entry.state === 'done' && entry.response?.answer ? (
              <GraphAnswerCard
                answer={entry.response.answer}
                graph={graph}
                context={entry.response.context}
                onOpen={open}
                onContinue={pending ? undefined : () => void continueAnswer(entry.id)}
              />
            ) : (
              entry.response && <AskError entry={entry} onBuildIndexes={onBuildIndexes} />
            )}
          </React.Fragment>
        ))}
        <div ref={listEnd} />
      </div>

      <form
        className="cg-ask-form"
        onSubmit={(e) => {
          e.preventDefault();
          submit();
        }}
      >
        <textarea
          className="input-field"
          aria-label="Grafik hakkında soru"
          placeholder="Bu servis nereye bağlı, ne yapıyor?"
          value={question}
          onChange={(e) => setQuestion(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.shiftKey) {
              e.preventDefault();
              submit();
            }
          }}
        />
        <div className="cg-ask-actions">
          <button type="button" className="btn" disabled={entries.length === 0 || pending} onClick={clear}>
            <Eraser size={12} aria-hidden="true" /> Temizle
          </button>
          <button type="button" className="btn" disabled={!answered || pending} onClick={transfer}>
            <MessageSquareShare size={12} aria-hidden="true" /> Sohbete aktar
          </button>
          <button type="submit" className="btn btn-primary" disabled={!question.trim() || pending}>
            <Send size={12} aria-hidden="true" /> Sor
          </button>
        </div>
      </form>
    </aside>
  );
};

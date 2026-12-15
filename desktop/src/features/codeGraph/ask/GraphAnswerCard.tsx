import React, { useState } from 'react';
import { ArrowRight, FileCode2, ListEnd } from 'lucide-react';
import type { CodeGraph } from '../types';
import { AnswerMarkdown } from './AnswerMarkdown';
import { groupLinks, nodeLabel, relationName } from './answerView';
import type { CodeGraphAnswer, CodeGraphAnswerLink, CodeGraphAskContextInfo } from './types';

export interface GraphAnswerCardProps {
  answer: CodeGraphAnswer;
  graph: CodeGraph | null;
  context: CodeGraphAskContextInfo | null;
  /** Opens the file of a chip at its line. */
  onOpen: (link: Pick<CodeGraphAnswerLink, 'nodeId' | 'path' | 'line'>) => void;
  /** Asks the model to go on with an answer cut off at the output limit; omit to hide "Devam et". */
  onContinue?: () => void;
}

/** A `path:line` chip that opens the file in the editor. */
const FileChip: React.FC<{ link: CodeGraphAnswerLink; onOpen: GraphAnswerCardProps['onOpen'] }> = ({
  link,
  onOpen
}) => {
  const file = link.path.slice(link.path.lastIndexOf('/') + 1);
  return (
    <button
      type="button"
      className="cg-chip"
      title={`${link.path}:${link.line} dosyasını aç`}
      aria-label={`${link.path}:${link.line} dosyasını aç`}
      onClick={() => onOpen(link)}
    >
      <FileCode2 size={11} aria-hidden="true" />
      {file}:{link.line}
    </button>
  );
};

/**
 * The answer to a graph question as a readable card: the summary, "Ne yapıyor" bullets, the files it is
 * connected to (what it uses / what uses it) with chips that open them, and the main call chain as a small
 * flow. A prose answer (a model that ignored the format) shows whole, as markdown, with its files as links.
 * An answer cut off at the output limit says so and offers "Devam et".
 */
export const GraphAnswerCard: React.FC<GraphAnswerCardProps> = ({ answer, graph, context, onOpen, onContinue }) => {
  const [showRaw, setShowRaw] = useState(false);
  const groups = groupLinks(answer.connections);
  const flowNodes = graph ? new Map(graph.layers.flatMap((l) => l.nodes).map((n) => [n.id, n])) : new Map();

  return (
    <article className="cg-answer" aria-label="Modelin yanıtı">
      <div className={answer.structured ? 'cg-answer-summary' : 'cg-answer-summary is-prose'}>
        <AnswerMarkdown text={answer.summary} graph={graph} onOpen={onOpen} />
      </div>
      {answer.truncated && (
        <div className="cg-answer-cut" role="note">
          <span>Yanıt uzunluk sınırında kesildi.</span>
          {onContinue && (
            <button
              type="button"
              className="btn"
              title="Modelden yanıta kaldığı yerden devam etmesini ister."
              onClick={onContinue}
            >
              <ListEnd size={12} aria-hidden="true" /> Devam et
            </button>
          )}
        </div>
      )}

      {answer.whatItDoes.length > 0 && (
        <section>
          <h4>Ne yapıyor</h4>
          <ul className="cg-answer-list">
            {answer.whatItDoes.map((item, i) => (
              <li key={i}>{item}</li>
            ))}
          </ul>
        </section>
      )}

      {groups.map((group) => (
        <section key={group.title}>
          <h4>{group.title}</h4>
          <ul className="cg-answer-links">
            {group.links.map((link, i) => (
              <li key={`${link.path}:${link.line}:${i}`}>
                <span className="cg-answer-link-name">{link.label}</span>
                {relationName(link.relation) && (
                  <span className="cg-answer-relation">{relationName(link.relation)}</span>
                )}
                <FileChip link={link} onOpen={onOpen} />
                {link.note && <span className="cg-answer-note">{link.note}</span>}
              </li>
            ))}
          </ul>
        </section>
      ))}

      {answer.flow.length > 1 && (
        <section>
          <h4>Akış</h4>
          <ol className="cg-flow" aria-label="Ana çağrı zinciri">
            {answer.flow.map((id, i) => {
              const node = flowNodes.get(id);
              return (
                <li key={`${id}:${i}`}>
                  {i > 0 && <ArrowRight size={12} aria-hidden="true" className="cg-flow-arrow" />}
                  <button
                    type="button"
                    className="cg-flow-step"
                    title={node ? `${node.path}:${node.line}` : id}
                    onClick={() => onOpen({ nodeId: id, path: node?.path ?? id, line: node?.line ?? 1 })}
                  >
                    {nodeLabel(graph, id)}
                  </button>
                </li>
              );
            })}
          </ol>
        </section>
      )}

      <footer className="cg-answer-footer">
        {context && (
          <span>
            Bağlam: {context.nodes} dosya · {context.edges} bağlantı · {context.snippets} kod parçası
            {context.skippedSecretFiles > 0 && ` · ${context.skippedSecretFiles} gizli dosya gönderilmedi`}
            {context.truncated && ' · sınırlar nedeniyle kısaltıldı'}
          </span>
        )}
        {!answer.structured && answer.rawText && answer.rawText !== answer.summary && (
          <button type="button" className="cg-link-btn" onClick={() => setShowRaw((v) => !v)}>
            {showRaw ? 'Ham yanıtı gizle' : 'Ham yanıtı göster'}
          </button>
        )}
      </footer>
      {showRaw && <pre className="cg-answer-raw">{answer.rawText}</pre>}
    </article>
  );
};

import React, { useMemo } from 'react';
import { MessageContentRenderer } from '../../chat/components/MessageContent';
import { allNodes } from '../graphData';
import type { CodeGraph } from '../types';
import { findNodeByPath } from './answerView';
import type { CodeGraphAnswerLink } from './types';

export interface AnswerMarkdownProps {
  text: string;
  graph: CodeGraph | null;
  /** Still streaming: an unclosed code block is shown as it grows. */
  live?: boolean;
  onOpen: (link: Pick<CodeGraphAnswerLink, 'nodeId' | 'path' | 'line'>) => void;
}

/**
 * A model's text rendered as markdown (headings, lists, code) with the chat's renderer. File paths in backticks
 * become links; those of graph files open at the file's line.
 */
export const AnswerMarkdown: React.FC<AnswerMarkdownProps> = ({ text, graph, live, onOpen }) => {
  const knownFiles = useMemo(
    () => new Set(graph ? allNodes(graph).flatMap((n) => [n.path.toLowerCase(), n.id.toLowerCase()]) : []),
    [graph]
  );
  return (
    <div className="cg-answer-markdown">
      <MessageContentRenderer
        content={text}
        isLive={live}
        knownFiles={knownFiles}
        expandCode
        onOpenFile={(path) => {
          const node = findNodeByPath(graph, path);
          onOpen(node ? { nodeId: node.id, path: node.path, line: node.line } : { nodeId: null, path, line: 1 });
        }}
      />
    </div>
  );
};

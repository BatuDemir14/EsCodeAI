import React from 'react';
import { splitMessageSegments } from '../messageSegments';
import { CollapsibleCodeBlock } from './CollapsibleCodeBlock';
import { RichMarkdownBlock } from './RichMarkdownBlock';

export const MessageContentRenderer: React.FC<{
  content: string;
  isLive?: boolean;
  knownFiles: Set<string>;
  onOpenFile: (relPath: string) => void;
  onApplyCode: (code: string) => void;
}> = ({ content, isLive, knownFiles, onOpenFile, onApplyCode }) => {
  if (!content) return null;

  const segments = splitMessageSegments(content);

  return (
    <div>
      {segments.map((seg, idx) => {
        if (seg.type === 'code') {
          return (
            <CollapsibleCodeBlock
              key={idx}
              lang={seg.lang || 'code'}
              code={seg.text}
              streaming={Boolean(isLive && seg.unclosed)}
              onApplyCode={onApplyCode}
            />
          );
        }
        if (!seg.text.trim()) return null;
        return <RichMarkdownBlock key={idx} text={seg.text} knownFiles={knownFiles} onOpenFile={onOpenFile} />;
      })}
    </div>
  );
};

import React from 'react';
import { pressable } from '../../../shared/helpers/a11y';

const FILE_EXT_REGEX = /^[A-Za-z0-9_\-./\\]+\.(html|htm|css|scss|js|jsx|ts|tsx|cs|py|json|md|sql|yml|yaml|xml)$/i;

/** Formats inline bold (**...**), inline code (`...`), and clickable blue </> file chips */
function renderInlineFormatted(
  line: string,
  knownFiles: Set<string>,
  onOpenFile: (relPath: string) => void
): React.ReactNode[] {
  const tokens = line.split(/(\*\*[^*]+\*\*|`[^`]+`)/g);
  return tokens.map((tok, i) => {
    if (tok.startsWith('**') && tok.endsWith('**') && tok.length > 4) {
      return (
        <strong key={i} style={{ color: '#f4f4f5' }}>
          {tok.slice(2, -2)}
        </strong>
      );
    }
    if (tok.startsWith('`') && tok.endsWith('`') && tok.length > 2) {
      const inner = tok.slice(1, -1).trim();
      if (knownFiles.has(inner.toLowerCase()) || FILE_EXT_REGEX.test(inner)) {
        return (
          <span
            key={i}
            className="md-file-link"
            {...pressable(() => onOpenFile(inner))}
            title={`Editörde aç: ${inner}`}
          >
            <span style={{ color: '#f97316', fontSize: 11 }}>&lt;/&gt;</span>
            {inner}
          </span>
        );
      }
      return (
        <code key={i} className="md-inline-code">
          {inner}
        </code>
      );
    }
    return <React.Fragment key={i}>{tok}</React.Fragment>;
  });
}

export const RichMarkdownBlock: React.FC<{
  text: string;
  knownFiles: Set<string>;
  onOpenFile: (relPath: string) => void;
}> = ({ text, knownFiles, onOpenFile }) => {
  const lines = text.replaceAll('[[PLAN_COMPLETE]]', '').replace(/\r\n/g, '\n').split('\n');
  const elements: React.ReactNode[] = [];
  let listItems: React.ReactNode[] = [];

  const flushList = (keyPrefix: string) => {
    if (listItems.length > 0) {
      elements.push(<ul key={`ul-${keyPrefix}`}>{listItems}</ul>);
      listItems = [];
    }
  };

  lines.forEach((rawLine, idx) => {
    const trimmed = rawLine.trim();
    if (!trimmed) {
      flushList(String(idx));
      return;
    }

    if (/^#{1,4}\s+/.test(trimmed)) {
      flushList(String(idx));
      const clean = trimmed.replace(/^#{1,4}\s+/, '');
      elements.push(<h3 key={`h-${idx}`}>{renderInlineFormatted(clean, knownFiles, onOpenFile)}</h3>);
      return;
    }

    if (/^[-*•]\s+/.test(trimmed)) {
      const itemText = trimmed.replace(/^[-*•]\s+/, '');
      listItems.push(<li key={`li-${idx}`}>{renderInlineFormatted(itemText, knownFiles, onOpenFile)}</li>);
      return;
    }

    flushList(String(idx));
    elements.push(<p key={`p-${idx}`}>{renderInlineFormatted(rawLine, knownFiles, onOpenFile)}</p>);
  });

  flushList('end');
  return <div className="md-prose">{elements}</div>;
};

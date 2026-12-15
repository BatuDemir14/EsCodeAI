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

type ListKind = 'ul' | 'ol';

const HEADING = /^(#{1,6})\s+/;
const BULLET = /^[-*•+]\s+/;
const ORDERED = /^\d+[.)]\s+/;
const TASK = /^\[([ xX])\]\s+/;
const RULE = /^(?:-{3,}|\*{3,}|_{3,})$/;
const HEADING_TAGS = ['h1', 'h2', 'h3', 'h4', 'h4', 'h4'] as const;

/**
 * Line-based Markdown for assistant prose (fenced code is split off before, see `splitMessageSegments`), also used by
 * the editor's Markdown preview. It builds React elements only, never HTML strings, so text from the model or from a
 * file cannot inject markup: React escapes everything.
 */
export const RichMarkdownBlock: React.FC<{
  text: string;
  knownFiles: Set<string>;
  onOpenFile: (relPath: string) => void;
}> = ({ text, knownFiles, onOpenFile }) => {
  const lines = text.replaceAll('[[PLAN_COMPLETE]]', '').replace(/\r\n/g, '\n').split('\n');
  const elements: React.ReactNode[] = [];
  let listItems: React.ReactNode[] = [];
  let listKind: ListKind = 'ul';
  const inline = (line: string) => renderInlineFormatted(line, knownFiles, onOpenFile);

  const flushList = (keyPrefix: string) => {
    if (listItems.length > 0) {
      const List = listKind;
      elements.push(<List key={`${listKind}-${keyPrefix}`}>{listItems}</List>);
      listItems = [];
    }
  };

  const pushItem = (kind: ListKind, idx: number, itemText: string) => {
    if (kind !== listKind) flushList(String(idx));
    listKind = kind;
    const task = TASK.exec(itemText);
    if (!task) {
      listItems.push(<li key={`li-${idx}`}>{inline(itemText)}</li>);
      return;
    }
    const done = task[1] !== ' ';
    listItems.push(
      <li key={`li-${idx}`} className="md-task" data-done={done ? 'true' : 'false'}>
        <input type="checkbox" checked={done} readOnly disabled aria-label={done ? 'Tamamlandı' : 'Yapılacak'} />{' '}
        {inline(itemText.slice(task[0].length))}
      </li>
    );
  };

  lines.forEach((rawLine, idx) => {
    const trimmed = rawLine.trim();
    if (!trimmed) {
      flushList(String(idx));
      return;
    }

    const heading = HEADING.exec(trimmed);
    if (heading) {
      flushList(String(idx));
      const Tag = HEADING_TAGS[heading[1].length - 1];
      elements.push(<Tag key={`h-${idx}`}>{inline(trimmed.slice(heading[0].length))}</Tag>);
      return;
    }

    if (RULE.test(trimmed)) {
      flushList(String(idx));
      elements.push(<hr key={`hr-${idx}`} />);
      return;
    }

    if (BULLET.test(trimmed)) {
      pushItem('ul', idx, trimmed.replace(BULLET, ''));
      return;
    }

    if (ORDERED.test(trimmed)) {
      pushItem('ol', idx, trimmed.replace(ORDERED, ''));
      return;
    }

    flushList(String(idx));
    elements.push(<p key={`p-${idx}`}>{inline(rawLine)}</p>);
  });

  flushList('end');
  return <div className="md-prose">{elements}</div>;
};

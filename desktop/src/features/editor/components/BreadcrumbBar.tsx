import React from 'react';
import { Check, CheckCheck, FileDiff, Play, Save, Wand2, X } from 'lucide-react';
import { shortcutLabel } from '../../../shared/helpers/platform';
import { useChatStore } from '../../chat/store';
import { diffAddress } from '../../explorer/roots';
import { useWorkspaceRoots } from '../../explorer/store';
import { detectLanguage, isPlanPath, toForwardSlashes } from '../language';
import { useEditorStore } from '../store';
import type { EditorSelection, OpenEditorFile } from '../types';
import { MarkdownViewToggle } from './MarkdownViewToggle';

/** Builds the chat snippet for a code selection: @file reference, line range and fenced code. */
export function selectionChatSnippet(file: OpenEditorFile, selection: EditorSelection): string {
  const rangeTag = selection.range ? ` (L${selection.range.startLine}-L${selection.range.endLine})` : '';
  const lang = detectLanguage(file.relativePath);
  return `@${file.relativePath}${rangeTag}\n\`\`\`${lang}\n${selection.text}\n\`\`\`\n`;
}

const AddSelectionToChatButton: React.FC<{ file: OpenEditorFile; selection: EditorSelection }> = ({
  file,
  selection
}) => (
  <button
    className="btn btn-primary"
    style={{ padding: '3px 8px', fontSize: 11.5 }}
    title="Seçili kodu satır numarasıyla birlikte Chat'e ekle"
    aria-label="Seçili kodu satır numarasıyla birlikte Chat'e ekle"
    onClick={() => useChatStore.getState().insertIntoPrompt(selectionChatSnippet(file, selection))}
  >
    + Add to Chat{selection.range ? ` (L${selection.range.startLine}-${selection.range.endLine})` : ''}
  </button>
);

interface BreadcrumbBarProps {
  activeFile: OpenEditorFile | null;
  selection: EditorSelection;
  sideBySideDiff: boolean;
  onToggleInlineBar: () => void;
  onToggleSideBySide: () => void;
}

/** Breadcrumb plus file / diff review controls shown above the editor. */
export const BreadcrumbBar: React.FC<BreadcrumbBarProps> = ({
  activeFile,
  selection,
  sideBySideDiff,
  onToggleInlineBar,
  onToggleSideBySide
}) => {
  const activeDiffView = useEditorStore((s) => s.activeDiffView);
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const roots = useWorkspaceRoots();
  const isStreaming = useChatStore((s) => s.isStreaming);
  const editor = useEditorStore.getState();
  const buildPlan = (path: string) => useChatStore.getState().buildPlan(path);
  const currentSelection = selection.text;

  const activePlanPath = activeFile ? toForwardSlashes(activeFile.relativePath) : undefined;
  const isPlanFile = Boolean(activePlanPath && isPlanPath(activePlanPath));
  const activePendingDiff = activeFile
    ? pendingDiffs.find((d) => diffAddress(roots, d) === activeFile.relativePath && d.status === 0)
    : undefined;

  return (
    <div className="breadcrumb-bar">
      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
        <span>{activeDiffView ? activeDiffView.title : activeFile?.relativePath}</span>
        {activeFile && !activeDiffView && currentSelection.trim() && (
          <AddSelectionToChatButton file={activeFile} selection={selection} />
        )}

        {activePendingDiff && !activeDiffView && (
          <span className="chip" style={{ borderColor: 'var(--accent)', color: 'var(--accent)' }}>
            AI Change (+{activePendingDiff.addedLines} / -{activePendingDiff.removedLines})
          </span>
        )}
      </div>

      <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
        {activeFile && !activeDiffView && (
          <>
            <MarkdownViewToggle path={activeFile.relativePath} />
            {isPlanFile && (
              <button
                className="btn btn-success"
                style={{ padding: '3px 8px' }}
                disabled={isStreaming}
                onClick={() => buildPlan(activePlanPath!)}
                title="Açık Markdown planını kaynak alıp Agent modunda uygula"
                aria-label="Açık Markdown planını kaynak alıp Agent modunda uygula"
              >
                <Play size={12} /> Build Plan
              </button>
            )}
            <button
              className="btn"
              style={{ padding: '3px 8px' }}
              onClick={() => onToggleInlineBar()}
              title={shortcutLabel('AI Inline Edit (Ctrl+K)')}
              aria-label={shortcutLabel('AI Inline Edit (Ctrl+K)')}
            >
              <Wand2 size={12} color="var(--purple)" /> {shortcutLabel('Inline Edit (Ctrl+K)')}
            </button>
            <button
              className="btn"
              style={{ padding: '3px 8px' }}
              onClick={() => editor.saveFile(activeFile.relativePath)}
              title={shortcutLabel('Save File (Ctrl+S)')}
              aria-label={shortcutLabel('Save File (Ctrl+S)')}
            >
              <Save size={12} /> Save
            </button>
          </>
        )}

        {activeFile && !activeDiffView && currentSelection.trim() && (
          <AddSelectionToChatButton file={activeFile} selection={selection} />
        )}

        {activePendingDiff && !activeDiffView && (
          <button
            className="btn"
            style={{ padding: '3px 8px' }}
            onClick={() => editor.inspectPendingDiff(activePendingDiff)}
          >
            <FileDiff size={12} /> Compare Diff
          </button>
        )}

        {activeDiffView && (
          <button
            className="btn"
            style={{ padding: '3px 8px' }}
            onClick={() => onToggleSideBySide()}
            title="Satır İçi (Inline) veya Yan Yana (Side-by-Side) Diff görünümü"
            aria-label="Satır İçi (Inline) veya Yan Yana (Side-by-Side) Diff görünümü"
          >
            <FileDiff size={12} /> {sideBySideDiff ? 'Inline Diff' : 'Yan Yana Diff'}
          </button>
        )}

        {(activePendingDiff || activeDiffView?.pendingDiffId) && (
          <>
            <button
              className="btn btn-success"
              style={{ padding: '3px 8px' }}
              onClick={() => editor.acceptDiff((activeDiffView?.pendingDiffId || activePendingDiff?.id)!)}
            >
              <Check size={12} /> Onayla (Kabul Et)
            </button>
            <button
              className="btn btn-danger"
              style={{ padding: '3px 8px' }}
              onClick={() => editor.rejectDiff((activeDiffView?.pendingDiffId || activePendingDiff?.id)!)}
            >
              <X size={12} /> Geri Al
            </button>
          </>
        )}

        {pendingDiffs.length > 1 && (
          <>
            <button className="btn btn-success" style={{ padding: '3px 8px' }} onClick={editor.acceptAllDiffs}>
              <CheckCheck size={12} /> Tümünü Onayla ({pendingDiffs.length})
            </button>
            <button className="btn btn-danger" style={{ padding: '3px 8px' }} onClick={editor.rejectAllDiffs}>
              Tümünü Geri Al
            </button>
          </>
        )}
      </div>
    </div>
  );
};

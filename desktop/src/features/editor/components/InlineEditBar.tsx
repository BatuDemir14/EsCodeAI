import React, { useState } from 'react';
import { Sparkles } from 'lucide-react';
import { useEditorStore } from '../store';
import type { OpenEditorFile } from '../types';

/** Applies an inline-edit replacement: swaps the selection when there is one, otherwise the whole file. */
export function applyInlineEdit(fileContent: string, selection: string, replacement: string): string {
  return selection ? fileContent.replace(selection, replacement) : replacement;
}

interface InlineEditBarProps {
  activeFile: OpenEditorFile;
  currentSelection: string;
  onClose: () => void;
}

/** Ctrl+K AI inline edit bar. */
export const InlineEditBar: React.FC<InlineEditBarProps> = ({ activeFile, currentSelection, onClose }) => {
  const [inlinePrompt, setInlinePrompt] = useState('');
  const [inlineBusy, setInlineBusy] = useState(false);

  const handleInlineSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!inlinePrompt.trim() || inlineBusy) return;
    setInlineBusy(true);
    try {
      const editor = useEditorStore.getState();
      const res = await editor.runInlineEdit(inlinePrompt.trim(), currentSelection || activeFile.content);
      if (res) {
        editor.changeFileContent(
          activeFile.relativePath,
          applyInlineEdit(activeFile.content, currentSelection, res.replacementCode)
        );
        onClose();
        setInlinePrompt('');
      }
    } finally {
      setInlineBusy(false);
    }
  };

  return (
    <form className="inline-edit-bar" onSubmit={handleInlineSubmit}>
      <Sparkles size={14} color="var(--purple)" />
      <input
        className="input-field"
        style={{ flex: 1 }}
        autoFocus
        placeholder={
          currentSelection ? 'Describe how to transform the selected code...' : 'Describe how to transform this file...'
        }
        value={inlinePrompt}
        onChange={(e) => setInlinePrompt(e.target.value)}
      />
      <button type="submit" className="btn btn-primary" disabled={inlineBusy}>
        {inlineBusy ? 'Transforming...' : 'Generate'}
      </button>
      <button type="button" className="btn" onClick={onClose}>
        Cancel
      </button>
    </form>
  );
};

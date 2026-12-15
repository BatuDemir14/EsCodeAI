import React from 'react';
import { Code2, Eye } from 'lucide-react';
import { useMarkdownViewMode, useMarkdownViewStore } from '../markdownView';

/** Preview / Source switch shown in the breadcrumb bar for an open Markdown file; nothing for other files. */
export const MarkdownViewToggle: React.FC<{ path: string }> = ({ path }) => {
  const mode = useMarkdownViewMode(path);
  if (!mode) return null;
  const setMode = useMarkdownViewStore.getState().setMode;
  return (
    <div className="md-view-toggle" role="group" aria-label="Markdown görünümü">
      <button
        className="btn"
        aria-pressed={mode === 'preview'}
        title="Markdown'ı işlenmiş (rendered) olarak göster"
        onClick={() => setMode(path, 'preview')}
      >
        <Eye size={12} /> Önizleme
      </button>
      <button
        className="btn"
        aria-pressed={mode === 'source'}
        title="Markdown kaynağını düzenleyicide göster"
        onClick={() => setMode(path, 'source')}
      >
        <Code2 size={12} /> Kaynak
      </button>
    </div>
  );
};

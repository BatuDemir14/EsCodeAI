import React from 'react';
import { MessageContentRenderer } from '../../chat/components/MessageContent';
import { useEditorStore } from '../store';
import type { OpenEditorFile } from '../types';

const NO_KNOWN_FILES = new Set<string>();

/**
 * Rendered view of an open Markdown file (agent plans open in it by default). It uses the chat's Markdown renderer,
 * which builds React elements and never HTML strings, so the file cannot inject markup or scripts. It shows the
 * buffer as it is in the editor, unsaved edits included; file references such as `src/app.ts` open in the editor.
 */
export const MarkdownPreview: React.FC<{ file: OpenEditorFile }> = ({ file }) => (
  <div className="markdown-preview" data-testid="markdown-preview" aria-label={`Önizleme: ${file.relativePath}`}>
    <div className="markdown-preview-body">
      {file.content.trim() ? (
        <MessageContentRenderer
          content={file.content}
          knownFiles={NO_KNOWN_FILES}
          onOpenFile={(path) => void useEditorStore.getState().openFile(path)}
          expandCode
        />
      ) : (
        <p className="markdown-preview-empty">Bu Markdown dosyası boş.</p>
      )}
    </div>
  </div>
);

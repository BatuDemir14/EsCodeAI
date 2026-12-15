import React, { lazy, Suspense, useCallback, useState } from 'react';
import { Sparkles } from 'lucide-react';
import { shortcutLabel } from '../../../shared/helpers/platform';
import { useSettingsStore } from '../../settings/store';
import { BottomDock } from '../../terminal/components/BottomDock';
import { useMarkdownViewMode } from '../markdownView';
import { useEditorStore } from '../store';
import type { EditorSelection, SymbolReferences } from '../types';
import { BreadcrumbBar } from './BreadcrumbBar';
import { EditorTabs } from './EditorTabs';
import { InlineEditBar } from './InlineEditBar';
import { MarkdownPreview } from './MarkdownPreview';
import { ReferencesModal } from './ReferencesModal';

const MonacoViewport = lazy(() => import('./MonacoViewport'));

const NO_SELECTION: EditorSelection = { text: '', range: null };

const EmptyEditor: React.FC = () => (
  <div className="empty-editor">
    <Sparkles size={36} color="var(--accent)" style={{ opacity: 0.9 }} />
    <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', justifyContent: 'center', marginTop: 6 }}>
      <span className="chip">{shortcutLabel('Ctrl+P')} Quick Open</span>
      <span className="chip">F12 Go to Definition</span>
      <span className="chip">Shift+F12 References</span>
      <span className="chip">{shortcutLabel('Ctrl+K')} Inline AI Edit</span>
      <span className="chip">{shortcutLabel('Ctrl+S')} Save</span>
    </div>
  </div>
);

/** Centre pane: editor tabs, review bar, Monaco viewport and the bottom dock. */
export const EditorPane: React.FC = () => {
  const theme = useSettingsStore((s) => s.settings?.theme ?? 'dark');
  const activeDiffView = useEditorStore((s) => s.activeDiffView);
  const activeFile = useEditorStore((s) => s.openFiles.find((f) => f.relativePath === s.activeFilePath) ?? null);
  const [showInlineBar, setShowInlineBar] = useState(false);
  const [selection, setSelection] = useState<EditorSelection>(NO_SELECTION);
  const [sideBySideDiff, setSideBySideDiff] = useState(false);
  const [symbolRefs, setSymbolRefs] = useState<SymbolReferences | null>(null);
  const toggleInlineBar = useCallback(() => setShowInlineBar((v) => !v), []);
  const markdownMode = useMarkdownViewMode(activeFile?.relativePath);
  // Markdown files (agent plans by default) can be shown rendered instead of in Monaco; a diff view always wins.
  const showPreview = Boolean(activeFile) && !activeDiffView && markdownMode === 'preview';

  return (
    <div className="center-pane">
      <EditorTabs />

      {(activeFile || activeDiffView) && (
        <BreadcrumbBar
          activeFile={activeFile}
          selection={selection}
          sideBySideDiff={sideBySideDiff}
          onToggleInlineBar={toggleInlineBar}
          onToggleSideBySide={() => setSideBySideDiff((v) => !v)}
        />
      )}

      {showInlineBar && activeFile && !activeDiffView && !showPreview && (
        <InlineEditBar
          activeFile={activeFile}
          currentSelection={selection.text}
          onClose={() => setShowInlineBar(false)}
        />
      )}

      <div className="editor-viewport">
        {showPreview && activeFile ? (
          <MarkdownPreview file={activeFile} />
        ) : activeDiffView || activeFile ? (
          <Suspense fallback={null}>
            <MonacoViewport
              theme={theme}
              activeFile={activeFile}
              activeDiffView={activeDiffView}
              sideBySideDiff={sideBySideDiff}
              onSelectionChange={setSelection}
              onToggleInlineBar={toggleInlineBar}
              onShowReferences={setSymbolRefs}
            />
          </Suspense>
        ) : (
          <EmptyEditor />
        )}
      </div>

      {symbolRefs && <ReferencesModal refs={symbolRefs} onClose={() => setSymbolRefs(null)} />}

      <BottomDock />
    </div>
  );
};

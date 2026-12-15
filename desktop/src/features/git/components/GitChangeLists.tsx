import React, { useCallback, useMemo, useState } from 'react';
import { Archive, Minus, Plus, RotateCcw, X } from 'lucide-react';
import { showToast } from '../../../shared/stores/toastStore';
import type { GitChangedFile, GitRootStatus } from '../../../types/api';
import { useEditorStore } from '../../editor/store';
import { addressOf } from '../../explorer/roots';
import { workspaceRoots } from '../../explorer/store';
import { useGitBulkStore } from '../bulkStore';
import {
  type ChangeGroup,
  emptySelection,
  type FileSelection,
  pruneSelection,
  rowKey,
  selectedPaths,
  selectRow
} from '../selection';
import { useGitStore } from '../store';
import { GitChangeSection, type RowHandlers } from './GitChangeSection';
import { GitDiscardDialog } from './GitDiscardDialog';
import { GitFileContextMenu, type GitFileMenuActions, type GitFileMenuState } from './GitFileContextMenu';
import { GitRecentCommits } from './GitRecentCommits';
import { GitStashList } from './GitStashList';
import { GitStashNameDialog } from './GitStashNameDialog';

/** Files in "Changes": unstaged, untracked, and staged files that were changed again afterwards (VS Code shows both). */
const hasWorkTreeChange = (f: GitChangedFile) => !f.isStaged || f.workTreeStatus.trim() !== '';

const headerButton = (label: string, icon: React.ReactNode, onClick: () => void) => (
  <button className="icon-btn" title={label} aria-label={label} onClick={onClick}>
    {icon}
  </button>
);

/**
 * Staged Changes, Changes, Stashes and recent commits of one repository, with VS Code's bulk actions: section header
 * buttons, multi-select (click, Ctrl/Cmd+click, Shift+click) with a selection bar, and a right-click menu per file.
 */
export const GitChangeLists: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const bulk = useGitBulkStore.getState();
  const root = repo.rootPath;
  const staged = useMemo(() => repo.changes.filter((c) => c.isStaged), [repo.changes]);
  const unstaged = useMemo(() => repo.changes.filter(hasWorkTreeChange), [repo.changes]);
  const ordered = useMemo(
    () => [
      ...staged.map((f) => rowKey('staged', f.relativePath)),
      ...unstaged.map((f) => rowKey('changes', f.relativePath))
    ],
    [staged, unstaged]
  );

  const [rawSelection, setSelection] = useState<FileSelection>(emptySelection);
  const selection = pruneSelection(rawSelection, ordered);
  const [menu, setMenu] = useState<GitFileMenuState | null>(null);
  const [discardFor, setDiscardFor] = useState<{ files: GitChangedFile[]; all: boolean } | null>(null);
  const [stashFor, setStashFor] = useState<string[] | null>(null);
  const closeMenu = useCallback(() => setMenu(null), []);

  /** The clicked file, or every selected file of its list when the clicked one is selected. */
  const targets = (path: string, group: ChangeGroup) =>
    selection.keys.includes(rowKey(group, path)) ? selectedPaths(selection, group) : [path];

  const stage = (paths: string[]) =>
    paths.length === 1 ? void git.stage(paths[0], root) : void bulk.stagePaths(paths, root);
  const unstage = (paths: string[]) =>
    paths.length === 1 ? void git.unstage(paths[0], root) : void bulk.unstagePaths(paths, root);
  const discard = (paths: string[]) =>
    setDiscardFor({ files: unstaged.filter((f) => paths.includes(f.relativePath)), all: false });

  const actions: GitFileMenuActions = {
    open: (path) => {
      const roots = workspaceRoots();
      const r = roots.find((x) => x.path === root);
      void useEditorStore.getState().openFile(r ? addressOf(roots, r, path) : path);
    },
    openDiff: (path, group) => void git.viewDiff(path, group === 'staged', root),
    stage,
    unstage,
    discard,
    stash: (paths) => setStashFor(paths),
    copyPaths: (paths, absolute) => {
      const sep = root.includes('\\') ? '\\' : '/';
      const text = paths
        .map((p) => (absolute ? `${root.replace(/[\\/]+$/, '')}${sep}${p.split('/').join(sep)}` : p))
        .join('\n');
      void navigator.clipboard?.writeText(text);
      showToast(paths.length > 1 ? `${paths.length} yol kopyalandı` : 'Yol kopyalandı');
    }
  };

  const handlers: RowHandlers = {
    isSelected: (key) => selection.keys.includes(key),
    select: (key, mods) => setSelection(selectRow(selection, ordered, key, mods)),
    openDiff: (f, group) => actions.openDiff(f.relativePath, group),
    openMenu: (f, group, x, y) => {
      const key = rowKey(group, f.relativePath);
      if (!selection.keys.includes(key)) setSelection({ keys: [key], anchor: key });
      setMenu({ x, y, group, paths: targets(f.relativePath, group) });
    },
    stage: (f) => stage(targets(f.relativePath, 'changes')),
    unstage: (f) => unstage(targets(f.relativePath, 'staged')),
    discard: (f) => discard(targets(f.relativePath, 'changes')),
    stash: (f, group) => setStashFor(targets(f.relativePath, group))
  };

  const selStaged = selectedPaths(selection, 'staged');
  const selChanges = selectedPaths(selection, 'changes');
  const selAll = [...new Set([...selStaged, ...selChanges])];
  const branch = repo.branch || 'HEAD';

  return (
    <div className="git-change-lists" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      {selection.keys.length > 1 && (
        <div
          role="toolbar"
          aria-label="Seçili dosyalar"
          className="tool-pill"
          style={{ display: 'flex', alignItems: 'center', gap: 2, padding: '3px 6px' }}
        >
          <span style={{ flex: 1, fontSize: 11.5 }}>{selection.keys.length} dosya seçili</span>
          {selChanges.length > 0 && headerButton("Seçilenleri stage'le", <Plus size={12} />, () => stage(selChanges))}
          {selStaged.length > 0 &&
            headerButton('Seçilenleri unstage et', <Minus size={12} />, () => unstage(selStaged))}
          {selChanges.length > 0 &&
            headerButton('Seçilenlerdeki değişiklikleri geri al', <RotateCcw size={11} />, () => discard(selChanges))}
          {headerButton("Seçilenleri stash'le", <Archive size={11} />, () => setStashFor(selAll))}
          {headerButton('Seçimi temizle', <X size={12} />, () => setSelection(emptySelection))}
        </div>
      )}

      {staged.length > 0 && (
        <GitChangeSection
          group="staged"
          title="STAGED CHANGES"
          files={staged}
          handlers={handlers}
          actions={headerButton('Tümünü unstage et', <Minus size={12} />, () => void bulk.unstageAll(root))}
        />
      )}

      <GitChangeSection
        group="changes"
        title="CHANGES"
        files={unstaged}
        empty="Working tree clean"
        handlers={handlers}
        actions={
          <>
            {headerButton("Tümünü stash'le", <Archive size={11} />, () => setStashFor([]))}
            {headerButton('Tüm değişiklikleri geri al', <RotateCcw size={11} />, () =>
              setDiscardFor({ files: unstaged, all: true })
            )}
            {headerButton("Tümünü stage'le", <Plus size={12} />, () => void git.stageAll(root))}
          </>
        }
      />

      <GitStashList repo={repo} />
      <GitRecentCommits repo={repo} />

      {menu && <GitFileContextMenu menu={menu} actions={actions} onClose={closeMenu} />}
      {discardFor && (
        <GitDiscardDialog
          files={discardFor.files}
          all={discardFor.all}
          onConfirm={(paths, deleteUntracked) => bulk.discardPaths(paths, deleteUntracked, root)}
          onClose={() => setDiscardFor(null)}
        />
      )}
      {stashFor && (
        <GitStashNameDialog
          paths={stashFor}
          defaultName={
            stashFor.length === 0
              ? `${branch}: tüm değişiklikler`
              : `${branch}: ${stashFor.length === 1 ? stashFor[0] : `${stashFor.length} dosya`}`
          }
          onConfirm={(name) =>
            stashFor.length === 0 ? bulk.stashAll(name, root) : bulk.stashPaths(stashFor, name, root)
          }
          onClose={() => setStashFor(null)}
        />
      )}
    </div>
  );
};

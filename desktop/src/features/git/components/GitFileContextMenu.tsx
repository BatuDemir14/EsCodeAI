import React, { useEffect, useRef } from 'react';
import { Archive, Copy, FileDiff, FileText, Minus, Plus, RotateCcw } from 'lucide-react';
import type { ChangeGroup } from '../selection';

export interface GitFileMenuState {
  x: number;
  y: number;
  group: ChangeGroup;
  /** Files the menu acts on: the right-clicked one, or the selection of its list when it was part of it. */
  paths: string[];
}

export interface GitFileMenuActions {
  open: (path: string) => void;
  openDiff: (path: string, group: ChangeGroup) => void;
  stage: (paths: string[]) => void;
  unstage: (paths: string[]) => void;
  discard: (paths: string[]) => void;
  stash: (paths: string[]) => void;
  copyPaths: (paths: string[], absolute: boolean) => void;
}

const labelStyle: React.CSSProperties = { display: 'inline-flex', alignItems: 'center', gap: 7 };

/** Right-click menu of a changed file (VS Code: Open File, Open Changes, Stage/Unstage, Discard, Stash, Copy Path). */
export const GitFileContextMenu: React.FC<{
  menu: GitFileMenuState;
  actions: GitFileMenuActions;
  onClose: () => void;
}> = ({ menu, actions, onClose }) => {
  const ref = useRef<HTMLDivElement>(null);
  const { paths, group } = menu;
  const many = paths.length > 1;

  useEffect(() => {
    ref.current?.querySelector<HTMLElement>('[role="menuitem"]')?.focus();
    const onDown = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) onClose();
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [onClose]);

  const item = (label: string, icon: React.ReactNode, run: () => void, danger = false) => (
    <button
      className={`explorer-ctx-item${danger ? ' danger' : ''}`}
      role="menuitem"
      onClick={() => {
        onClose();
        run();
      }}
    >
      <span style={labelStyle}>
        {icon} {label}
      </span>
    </button>
  );

  return (
    <div
      ref={ref}
      className="explorer-context-menu"
      role="menu"
      aria-label={many ? `${paths.length} dosya` : paths[0]}
      tabIndex={-1}
      style={{ left: menu.x, top: menu.y }}
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.stopPropagation();
          onClose();
          return;
        }
        if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
        e.preventDefault();
        const items = Array.from(ref.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? []);
        const at = items.indexOf(document.activeElement as HTMLElement);
        items[(at + (e.key === 'ArrowDown' ? 1 : items.length - 1)) % items.length]?.focus();
      }}
    >
      {!many && item('Dosyayı aç', <FileText size={13} />, () => actions.open(paths[0]))}
      {!many && item('Değişiklikleri aç', <FileDiff size={13} />, () => actions.openDiff(paths[0], group))}
      {!many && <div className="explorer-ctx-sep" />}
      {group === 'changes'
        ? item(many ? `${paths.length} dosyayı stage'le` : "Stage'le", <Plus size={13} />, () => actions.stage(paths))
        : item(many ? `${paths.length} dosyayı unstage et` : 'Unstage et', <Minus size={13} />, () =>
            actions.unstage(paths)
          )}
      {group === 'changes' &&
        item(
          many ? `${paths.length} dosyadaki değişiklikleri geri al…` : 'Değişiklikleri geri al…',
          <RotateCcw size={13} />,
          () => actions.discard(paths),
          true
        )}
      {item(many ? `${paths.length} dosyayı stash'le…` : "Stash'le…", <Archive size={13} />, () =>
        actions.stash(paths)
      )}
      <div className="explorer-ctx-sep" />
      {item(many ? 'Yolları kopyala' : 'Yolu kopyala', <Copy size={13} />, () => actions.copyPaths(paths, true))}
      {item(many ? 'Göreli yolları kopyala' : 'Göreli yolu kopyala', <Copy size={13} />, () =>
        actions.copyPaths(paths, false)
      )}
    </div>
  );
};

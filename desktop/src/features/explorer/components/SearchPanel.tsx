import React, { useState } from 'react';
import { Search } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import type { CodeSearchHit } from '../../../types/api';
import { useEditorStore } from '../../editor/store';
import { isMultiRoot, tryLocate } from '../roots';
import { useWorkspaceRoots, useWorkspaceStore } from '../store';
import { useDraftState } from '../../../shared/hooks/useDraftState';

const NO_HITS: CodeSearchHit[] = [];

/** Hits in result order, split by the root they were found in (one unnamed group for a single folder). */
export function groupHitsByRoot(
  hits: CodeSearchHit[],
  multiRoot: boolean
): { rootName: string; hits: CodeSearchHit[] }[] {
  if (!multiRoot) return hits.length > 0 ? [{ rootName: '', hits }] : [];
  const groups: { rootName: string; hits: CodeSearchHit[] }[] = [];
  for (const hit of hits) {
    const rootName = hit.rootName ?? '';
    const group = groups.find((g) => g.rootName === rootName);
    if (group) group.hits.push(hit);
    else groups.push({ rootName, hits: [hit] });
  }
  return groups;
}

export const SearchPanel: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const roots = useWorkspaceRoots();
  const multiRoot = isMultiRoot(roots);
  const searchCode = useWorkspaceStore((s) => s.searchCode);
  const openFile = useEditorStore((s) => s.openFile);
  const [searchQuery, setSearchQuery] = useDraftState('search.query', '');
  const [searchResults, setSearchResults] = useDraftState<CodeSearchHit[]>('search.results', NO_HITS);
  const [searching, setSearching] = useState(false);

  const handleSearch = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!searchQuery.trim() || !workspacePath) return;
    setSearching(true);
    try {
      setSearchResults(await searchCode(searchQuery.trim()));
    } finally {
      setSearching(false);
    }
  };

  return (
    <SidebarPanel title="Codebase Search">
      <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <form onSubmit={handleSearch} style={{ display: 'flex', gap: 5 }}>
          <input
            className="input-field"
            style={{ flex: 1 }}
            placeholder="Search symbols or text..."
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
          <button type="submit" className="btn btn-primary" aria-label="Search" disabled={searching}>
            <Search size={13} />
          </button>
        </form>
        <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
          {searching ? 'Searching...' : `${searchResults.length} match(es)`}
        </div>
        {groupHitsByRoot(searchResults, multiRoot).map((group) => (
          <section key={group.rootName} aria-label={group.rootName ? `Results in ${group.rootName}` : 'Results'}>
            {group.rootName && (
              <div className="group-heading">
                {group.rootName} <span className="group-heading-count">({group.hits.length})</span>
              </div>
            )}
            {group.hits.map((hit, idx) => (
              <div
                key={`${hit.relativePath}-${hit.lineNumber}-${idx}`}
                className="tool-pill"
                style={{ cursor: 'pointer' }}
                {...pressable(() => void openFile(hit.relativePath))}
              >
                <div style={{ fontWeight: 600, color: 'var(--accent)', fontSize: 11.5 }}>
                  {/* Inside a root group the root name is in the heading, so the row shows the path in the root. */}
                  {(multiRoot ? tryLocate(roots, hit.relativePath)?.rel : null) ?? hit.relativePath}:{hit.lineNumber}
                </div>
                <div
                  style={{
                    fontFamily: 'var(--font-mono)',
                    fontSize: 11,
                    color: 'var(--text-secondary)',
                    overflow: 'hidden',
                    textOverflow: 'ellipsis',
                    whiteSpace: 'nowrap'
                  }}
                >
                  {hit.linePreview}
                </div>
              </div>
            ))}
          </section>
        ))}
      </div>
    </SidebarPanel>
  );
};

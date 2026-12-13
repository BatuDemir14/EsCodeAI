import React, { useState } from 'react';
import { Search } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import type { CodeSearchHit } from '../../../types/api';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../store';
import { useDraftState } from '../../../shared/hooks/useDraftState';

const NO_HITS: CodeSearchHit[] = [];

export const SearchPanel: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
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
        {searchResults.map((hit, idx) => (
          <div
            key={`${hit.relativePath}-${hit.lineNumber}-${idx}`}
            className="tool-pill"
            style={{ cursor: 'pointer' }}
            {...pressable(() => void openFile(hit.relativePath))}
          >
            <div style={{ fontWeight: 600, color: 'var(--accent)', fontSize: 11.5 }}>
              {hit.relativePath}:{hit.lineNumber}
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
      </div>
    </SidebarPanel>
  );
};

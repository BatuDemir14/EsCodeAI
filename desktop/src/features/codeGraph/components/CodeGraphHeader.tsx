import React from 'react';
import { CircleHelp, Search, Sparkles, Waypoints, X } from 'lucide-react';
import { useCodeGraphAskStore } from '../ask/store';
import { DIRECTION_OPTIONS, HELP } from '../help';
import { useCodeGraphStore } from '../store';
import type { CodeGraphDirection } from '../types';

const DEPTH_HELP: Record<number, string> = {
  1: 'Yalnızca doğrudan bağlı dosyalar.',
  2: 'Doğrudan bağlılar ve onların bağlıları.',
  3: 'Üç adıma kadar uzaktaki dosyalar.',
  4: 'Dört adıma kadar; büyük projelerde grafik kalabalıklaşır.'
};

/** The title, the search with depth and direction, and the "Modele sor", "?" and close buttons. Every control explains itself. */
export const CodeGraphHeader: React.FC = () => {
  const { query, depth, direction, status, guideOpen } = useCodeGraphStore();
  const { closeView, setQuery, setDepth, setDirection, search, setGuideOpen } = useCodeGraphStore.getState();
  const asking = useCodeGraphAskStore((s) => s.panelOpen);
  const directionHelp = DIRECTION_OPTIONS.find((d) => d.value === direction)?.help ?? '';

  return (
    <header className="cg-header">
      <h2>
        <Waypoints size={16} aria-hidden="true" /> Kod Grafiği
      </h2>
      <form
        className="cg-search"
        role="search"
        onSubmit={(e) => {
          e.preventDefault();
          void search();
        }}
      >
        <input
          className="input-field"
          autoFocus
          aria-label="Kavram, sembol ya da dosya adı"
          title={HELP.search}
          placeholder="Kavram ya da sembol (ör. payment, ToolBroker)"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
        <label title={HELP.depth}>
          Derinlik
          <select
            className="input-field"
            title={`${HELP.depth} Şu an: ${DEPTH_HELP[depth] ?? depth}`}
            value={depth}
            onChange={(e) => setDepth(Number(e.target.value))}
          >
            {[1, 2, 3, 4].map((d) => (
              <option key={d} value={d} title={DEPTH_HELP[d]}>
                {d}
              </option>
            ))}
          </select>
        </label>
        <label title={HELP.direction}>
          Yön
          <select
            className="input-field"
            title={`${HELP.direction} Şu an: ${directionHelp}`}
            value={direction}
            onChange={(e) => setDirection(e.target.value as CodeGraphDirection)}
          >
            {DIRECTION_OPTIONS.map((d) => (
              <option key={d.value} value={d.value} title={d.help}>
                {d.label}
              </option>
            ))}
          </select>
        </label>
        <button
          type="submit"
          className="btn btn-primary"
          title={HELP.submit}
          disabled={!query.trim() || status === 'loading'}
        >
          <Search size={13} aria-hidden="true" /> Ara
        </button>
      </form>
      <button
        type="button"
        className={`btn${asking ? ' btn-primary' : ''}`}
        aria-pressed={asking}
        title={HELP.ask}
        onClick={() => useCodeGraphAskStore.getState().togglePanel()}
      >
        <Sparkles size={13} aria-hidden="true" /> Modele sor
      </button>
      <button
        type="button"
        className="icon-btn"
        aria-pressed={guideOpen}
        title={HELP.guide}
        aria-label="Nasıl kullanılır"
        onClick={() => setGuideOpen(!guideOpen)}
      >
        <CircleHelp size={16} />
      </button>
      <button
        type="button"
        className="icon-btn"
        title={HELP.close}
        aria-label="Kod Grafiğini kapat"
        onClick={closeView}
      >
        <X size={16} />
      </button>
    </header>
  );
};

import React from 'react';
import { EDGE_KINDS, edgeKindName } from '../graphData';
import { edgeKindHelp, HELP } from '../help';

/** What the edge colours and the dashed line mean, plus the note that layers and edges are inferred. */
export const GraphLegend: React.FC = () => (
  <div className="cg-legend">
    <ul className="cg-legend-kinds" aria-label="Bağlantı türleri">
      {EDGE_KINDS.map((kind) => (
        <li key={kind} title={edgeKindHelp(kind)}>
          <svg width="26" height="8" aria-hidden="true">
            <path className={`cg-edge cg-edge-${kind}`} d="M 1 4 H 25" />
          </svg>
          {edgeKindName(kind)} ({kind})
        </li>
      ))}
      <li title={HELP.crossRoot}>
        <svg width="26" height="8" aria-hidden="true">
          <path className="cg-edge cg-edge-imports is-cross-root" d="M 1 4 H 25" />
        </svg>
        kökler arası (kesikli)
      </li>
    </ul>
    <p className="cg-inferred-note" role="note">
      Katmanlar proje ve klasör adlarından <strong>tahmin edilir</strong>; bağlantılar ad eşleşmesidir, derleyici
      çözümlemesi değildir.
    </p>
  </div>
);

import React, { lazy, Suspense, useMemo } from 'react';
import type { ToolExecutionRecord } from '../../../types/api';
import { parseGraph } from '../graphData';

// Only a turn that used `code_graph` loads the card (and, through it, the drawing).
const CodeGraphCard = lazy(() => import('./CodeGraphCard').then((m) => ({ default: m.CodeGraphCard })));

/** The cards of a turn's tool calls that have something to show besides text: today the `code_graph` results. */
export const ToolResultCards: React.FC<{ tools: ToolExecutionRecord[] }> = ({ tools }) => {
  const graphs = useMemo(
    () =>
      tools
        .filter((t) => t.toolName === 'code_graph' && t.displayJson)
        .map((t) => ({ callId: t.callId, graph: parseGraph(t.displayJson) }))
        .filter((g) => g.graph !== null),
    [tools]
  );
  if (graphs.length === 0) return null;

  return (
    <Suspense fallback={null}>
      {graphs.map(({ callId, graph }) => (graph ? <CodeGraphCard key={callId} graph={graph} /> : null))}
    </Suspense>
  );
};

import { useMemo } from 'react';
import { useWorkspaceRoots } from '../explorer/store';
import { countAll } from './model';
import type { DiagnosticCounts } from './model';
import { useDiagnosticsStore } from './store';

/** Errors and warnings of every open root. */
export function useProblemCounts(): DiagnosticCounts {
  const files = useDiagnosticsStore((s) => s.files);
  const roots = useWorkspaceRoots();
  return useMemo(
    () =>
      countAll(
        files,
        roots.map((r) => r.path)
      ),
    [files, roots]
  );
}

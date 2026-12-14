import { useCallback } from 'react';
import { create } from 'zustand';

type Updater<T> = T | ((prev: T) => T);

const useDraftStore = create<{ values: Record<string, unknown> }>(() => ({ values: {} }));

/**
 * `useState` for form drafts that must survive the component being unmounted (for example when the user
 * switches sidebar tabs). Values are kept in memory for the lifetime of the page.
 * `initial` must be referentially stable (a primitive or a module-level constant).
 */
export function useDraftState<T>(key: string, initial: T): [T, (next: Updater<T>) => void] {
  const value = useDraftStore((s) => (key in s.values ? (s.values[key] as T) : initial));
  const setValue = useCallback(
    (next: Updater<T>) =>
      useDraftStore.setState((s) => {
        const prev = key in s.values ? (s.values[key] as T) : initial;
        const resolved = typeof next === 'function' ? (next as (prev: T) => T)(prev) : next;
        return { values: { ...s.values, [key]: resolved } };
      }),
    [key, initial]
  );
  return [value, setValue];
}

/** Clears every draft (used by tests). */
export function resetDraftState(): void {
  useDraftStore.setState({ values: {} });
}

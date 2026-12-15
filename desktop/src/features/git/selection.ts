/** Which list a changed file is shown in: "Staged Changes" or "Changes". A file can be in both. */
export type ChangeGroup = 'staged' | 'changes';

/** Key of one row: the same path can be selected in both lists independently. */
export const rowKey = (group: ChangeGroup, path: string): string => `${group}:${path}`;

export function parseRowKey(key: string): { group: ChangeGroup; path: string } {
  const colon = key.indexOf(':');
  return { group: key.slice(0, colon) as ChangeGroup, path: key.slice(colon + 1) };
}

export interface FileSelection {
  keys: string[];
  /** The row a Shift+click range starts from (the last plain or Ctrl/Cmd click). */
  anchor: string | null;
}

export const emptySelection: FileSelection = { keys: [], anchor: null };

export interface SelectModifiers {
  /** Ctrl (Windows/Linux) or Cmd (macOS): add/remove one row. */
  toggle: boolean;
  /** Shift: select the range from the anchor to this row. */
  range: boolean;
}

/**
 * VS Code list selection. `ordered` is every row key in display order (staged list first, then changes).
 * Plain click: only this row. Ctrl/Cmd+click: toggle it. Shift+click: anchor..row (Ctrl/Cmd+Shift adds the range).
 */
export function selectRow(
  current: FileSelection,
  ordered: readonly string[],
  key: string,
  { toggle, range }: SelectModifiers
): FileSelection {
  if (range && current.anchor && ordered.includes(current.anchor)) {
    const a = ordered.indexOf(current.anchor);
    const b = ordered.indexOf(key);
    const span = ordered.slice(Math.min(a, b), Math.max(a, b) + 1);
    const keys = toggle ? [...new Set([...current.keys, ...span])] : span;
    return { keys: ordered.filter((k) => keys.includes(k)), anchor: current.anchor };
  }
  if (toggle) {
    const keys = current.keys.includes(key) ? current.keys.filter((k) => k !== key) : [...current.keys, key];
    return { keys: ordered.filter((k) => keys.includes(k)), anchor: key };
  }
  return { keys: [key], anchor: key };
}

/** Drops keys whose rows are gone (after a refresh), keeping display order. */
export function pruneSelection(current: FileSelection, ordered: readonly string[]): FileSelection {
  const keys = ordered.filter((k) => current.keys.includes(k));
  const anchor = current.anchor && ordered.includes(current.anchor) ? current.anchor : null;
  return keys.length === current.keys.length && anchor === current.anchor ? current : { keys, anchor };
}

/** Paths of the selected rows in `group`. */
export function selectedPaths(selection: FileSelection, group: ChangeGroup): string[] {
  return selection.keys
    .map(parseRowKey)
    .filter((k) => k.group === group)
    .map((k) => k.path);
}

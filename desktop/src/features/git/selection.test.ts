import { describe, expect, it } from 'vitest';
import { emptySelection, pruneSelection, rowKey, selectedPaths, selectRow } from './selection';

const ordered = [rowKey('staged', 'a'), rowKey('changes', 'a'), rowKey('changes', 'b'), rowKey('changes', 'c')];
const plain = { toggle: false, range: false };
const toggle = { toggle: true, range: false };
const range = { toggle: false, range: true };

describe('selection', () => {
  it('a plain click selects only that row and anchors there', () => {
    const s = selectRow({ keys: [ordered[0], ordered[2]], anchor: ordered[0] }, ordered, ordered[3], plain);
    expect(s).toEqual({ keys: [ordered[3]], anchor: ordered[3] });
  });

  it('Ctrl/Cmd+click adds and removes rows, keeping display order', () => {
    let s = selectRow(emptySelection, ordered, ordered[3], plain);
    s = selectRow(s, ordered, ordered[1], toggle);
    expect(s.keys).toEqual([ordered[1], ordered[3]]);
    s = selectRow(s, ordered, ordered[3], toggle);
    expect(s.keys).toEqual([ordered[1]]);
  });

  it('Shift+click selects the range from the anchor, in either direction; Ctrl+Shift adds it', () => {
    const anchored = selectRow(emptySelection, ordered, ordered[3], plain);
    expect(selectRow(anchored, ordered, ordered[1], range).keys).toEqual(ordered.slice(1));

    const withFirst = selectRow(selectRow(emptySelection, ordered, ordered[0], plain), ordered, ordered[2], toggle);
    const added = selectRow(withFirst, ordered, ordered[3], { toggle: true, range: true });
    expect(added.keys).toEqual([ordered[0], ordered[2], ordered[3]]);
  });

  it('a refresh drops rows that are gone; paths are reported per list', () => {
    const s = { keys: [ordered[0], ordered[2], 'changes:gone'], anchor: 'changes:gone' };
    const pruned = pruneSelection(s, ordered);
    expect(pruned).toEqual({ keys: [ordered[0], ordered[2]], anchor: null });
    expect(selectedPaths(pruned, 'staged')).toEqual(['a']);
    expect(selectedPaths(pruned, 'changes')).toEqual(['b']);
    expect(pruneSelection(pruned, ordered)).toBe(pruned);
  });
});

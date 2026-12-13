import type { CodeSearchHit } from '../../types/api';

const DECLARATION_KEYWORDS =
  'class|interface|record|struct|enum|type|function|const|let|var|def|export\\s+(?:default\\s+)?(?:function|class|const|interface|type)';

/** Picks the search hit that most likely declares `symbol`; falls back to the first hit. */
export function pickDefinitionHit(hits: CodeSearchHit[], symbol: string): CodeSearchHit | undefined {
  if (hits.length === 0) return undefined;
  const declRegex = new RegExp(`\\b(${DECLARATION_KEYWORDS})\\s+${symbol}\\b`);
  return hits.find((h) => declRegex.test(h.linePreview)) ?? hits[0];
}

export function samePath(a: string, b: string): boolean {
  return a.replace(/\\/g, '/') === b.replace(/\\/g, '/');
}

import type { ToolExecutionRecord } from '../../types/api';

/** Trace label of `web_search` (query + result count) and `web_fetch` (URL); null for other tools. */
export function describeWebTool(tool: ToolExecutionRecord): { verb: string; target: string } | null {
  if (tool.toolName !== 'web_search' && tool.toolName !== 'web_fetch') return null;
  let args: { query?: unknown; url?: unknown } = {};
  try {
    args = JSON.parse(tool.argumentsJson || '{}');
  } catch {
    args = {};
  }

  if (tool.toolName === 'web_fetch') {
    return { verb: 'Web sayfası okunuyor', target: typeof args.url === 'string' ? args.url : 'URL' };
  }

  const query = typeof args.query === 'string' ? args.query : '';
  const count = resultCount(tool.displayJson);
  const suffix = count === null ? '' : ` · ${count} sonuç`;
  return { verb: "Web'de aranıyor", target: `${query ? `"${query}"` : 'sorgu'}${suffix}` };
}

function resultCount(displayJson: string | null | undefined): number | null {
  if (!displayJson) return null;
  try {
    const parsed = JSON.parse(displayJson) as { kind?: unknown; resultCount?: unknown };
    return parsed.kind === 'web_search' && typeof parsed.resultCount === 'number' ? parsed.resultCount : null;
  } catch {
    return null;
  }
}

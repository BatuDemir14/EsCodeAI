import type { McpServerState } from '../../types/mcp';

/** Turkish label and colour of a server state. */
export function mcpStateLabel(state: McpServerState): { text: string; color: string } {
  switch (state) {
    case 'Ready':
      return { text: 'Bağlı', color: '#4ade80' };
    case 'Starting':
      return { text: 'Başlatılıyor…', color: '#facc15' };
    case 'Failed':
      return { text: 'Hata', color: '#f87171' };
    case 'AwaitingApproval':
      return { text: 'Onay bekliyor', color: '#fbbf24' };
    default:
      return { text: 'Kapalı', color: '#a1a1aa' };
  }
}

/** Splits "a b 'c d'" into arguments for the add form (quotes group, no shell expansion). */
export function splitArgs(text: string): string[] {
  const out: string[] = [];
  const re = /"([^"]*)"|'([^']*)'|(\S+)/g;
  let m: RegExpExecArray | null;
  while ((m = re.exec(text)) !== null) out.push(m[1] ?? m[2] ?? m[3]);
  return out;
}

/** Parses "NAME=value" lines into a map; lines without "=" are ignored. */
export function parsePairs(text: string, separator = '='): Record<string, string> {
  const map: Record<string, string> = {};
  for (const line of text.split('\n')) {
    const idx = line.indexOf(separator);
    if (idx <= 0) continue;
    map[line.slice(0, idx).trim()] = line.slice(idx + 1).trim();
  }
  return map;
}

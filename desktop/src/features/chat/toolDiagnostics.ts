import type { ToolExecutionRecord } from '../../types/api';
import type { DiagnosticSeverity } from '../../types/diagnostics';

/** Tools whose result may carry language-server diagnostics. */
const EDIT_TOOLS = new Set(['write_file', 'edit_file', 'batch_write_files']);
export const GET_DIAGNOSTICS_TOOL = 'get_diagnostics';

export interface ToolDiagnosticLine {
  /** File address as the agent sees it (`rootName:path` in a multi-root workspace). Empty for an unparsed line. */
  address: string;
  line: number;
  column: number;
  severity: DiagnosticSeverity;
  code: string;
  message: string;
  /** The line as the tool wrote it. */
  raw: string;
}

export interface ToolDiagnostics {
  /** The tool reported that the changed files have no errors. */
  clean: boolean;
  errors: number;
  warnings: number;
  lines: ToolDiagnosticLine[];
  /** Diagnostics the tool counted but did not list ("... 3 more error(s) not shown"). */
  hidden: number;
}

const CLEAN_RE = /Language server:\s*no errors/i;
const BLOCK_RE = /<diagnostics\b([^>]*)>([\s\S]*?)<\/diagnostics>/i;
const LINE_RE = /^(.+?):(\d+):(\d+)\s+(.*)$/;
const MORE_RE = /^(?:\.{3}|…)\s*(\d+)\s+more\b/i;
const SEVERITIES: DiagnosticSeverity[] = ['error', 'warning', 'information', 'hint'];

/** The text a tool returned: the `message` of the JSON result of an edit tool, or the plain text. */
function resultText(tool: ToolExecutionRecord): string {
  const content = tool.resultContent ?? '';
  if (!EDIT_TOOLS.has(tool.toolName)) return content;
  try {
    const parsed: unknown = JSON.parse(content);
    if (parsed && typeof parsed === 'object' && typeof (parsed as { message?: unknown }).message === 'string') {
      return (parsed as { message: string }).message;
    }
  } catch {
    // Not JSON (older backend, error text): search the raw content.
  }
  return content;
}

function attrNumber(attrs: string, name: string): number | undefined {
  const m = new RegExp(`\\b${name}\\s*=\\s*"(\\d+)"`, 'i').exec(attrs);
  return m ? Number(m[1]) : undefined;
}

/** One `path:line:col [severity] [CODE] message` line; anything else is kept as an unparsed line. */
export function parseDiagnosticLine(raw: string): ToolDiagnosticLine {
  const m = LINE_RE.exec(raw);
  if (!m) return { address: '', line: 0, column: 0, severity: 'error', code: '', message: raw, raw };
  let rest = m[4].trim();
  let severity: DiagnosticSeverity = 'error';
  const first = rest.split(/\s+/, 1)[0]?.toLowerCase() as DiagnosticSeverity;
  if (SEVERITIES.includes(first)) {
    severity = first;
    rest = rest.slice(first.length).trim();
  }
  let code = '';
  const codeMatch = /^([A-Za-z]{1,12}\d+)\s+/.exec(rest);
  if (codeMatch) {
    code = codeMatch[1];
    rest = rest.slice(codeMatch[0].length);
  }
  return { address: m[1].trim(), line: Number(m[2]), column: Number(m[3]), severity, code, message: rest, raw };
}

/**
 * Diagnostics an edit tool (`write_file`, `edit_file`, `batch_write_files`) or `get_diagnostics` reported in its
 * result, or null when the result has none. Never throws.
 */
export function parseToolDiagnostics(tool: ToolExecutionRecord): ToolDiagnostics | null {
  if (!EDIT_TOOLS.has(tool.toolName) && tool.toolName !== GET_DIAGNOSTICS_TOOL) return null;
  const text = resultText(tool);
  if (!text) return null;
  const block = BLOCK_RE.exec(text);
  if (!block) {
    return CLEAN_RE.test(text) ? { clean: true, errors: 0, warnings: 0, lines: [], hidden: 0 } : null;
  }
  const lines: ToolDiagnosticLine[] = [];
  let hidden = 0;
  for (const rawLine of block[2].split(/\r?\n/)) {
    const raw = rawLine.trim();
    if (!raw) continue;
    const more = MORE_RE.exec(raw);
    if (more) {
      hidden += Number(more[1]);
      continue;
    }
    lines.push(parseDiagnosticLine(raw));
  }
  const listed = (sev: DiagnosticSeverity) => lines.filter((l) => l.address && l.severity === sev).length;
  const errors = attrNumber(block[1], 'errors') ?? listed('error') + hidden;
  const warnings = attrNumber(block[1], 'warnings') ?? listed('warning');
  return { clean: errors === 0 && warnings === 0 && lines.length === 0, errors, warnings, lines, hidden };
}

/** "2 hata, 1 uyarı" / "hata yok". */
export function diagnosticsSummaryText(d: ToolDiagnostics): string {
  const parts: string[] = [];
  if (d.errors > 0) parts.push(`${d.errors} hata`);
  if (d.warnings > 0) parts.push(`${d.warnings} uyarı`);
  if (parts.length === 0) return d.lines.length > 0 ? `${d.lines.length} kayıt` : 'hata yok';
  return parts.join(', ');
}

import type { DiagnosticSeverity, FileDiagnostic } from '../../types/diagnostics';

/** Owner of the language-server markers on Monaco models. */
export const LSP_MARKER_OWNER = 'escode-lsp';

/** Values of `monaco.MarkerSeverity` (kept here so the conversion needs no Monaco instance). */
export const MONACO_MARKER_SEVERITY = { Hint: 1, Info: 2, Warning: 4, Error: 8 } as const;

export type MarkerSeverityEnum = { Hint: number; Info: number; Warning: number; Error: number };

/** The fields of `monaco.editor.IMarkerData` the editor needs. */
export interface DiagnosticMarker {
  severity: number;
  message: string;
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
  source?: string;
  code?: string;
}

function severityOf(severity: DiagnosticSeverity, enumValues: MarkerSeverityEnum): number {
  switch (severity) {
    case 'error':
      return enumValues.Error;
    case 'warning':
      return enumValues.Warning;
    case 'information':
      return enumValues.Info;
    case 'hint':
      return enumValues.Hint;
    default:
      return enumValues.Info;
  }
}

const positive = (n: unknown, fallback: number) =>
  typeof n === 'number' && Number.isFinite(n) && n >= 1 ? n : fallback;

/** Converts diagnostics to Monaco markers. A range that ends before it starts is widened to one character. */
export function toMarkers(
  diagnostics: readonly FileDiagnostic[],
  enumValues: MarkerSeverityEnum = MONACO_MARKER_SEVERITY
): DiagnosticMarker[] {
  return diagnostics.map((d) => {
    const startLineNumber = positive(d.line, 1);
    const startColumn = positive(d.column, 1);
    let endLineNumber = positive(d.endLine, startLineNumber);
    let endColumn = positive(d.endColumn, startColumn + 1);
    if (endLineNumber < startLineNumber || (endLineNumber === startLineNumber && endColumn <= startColumn)) {
      endLineNumber = startLineNumber;
      endColumn = startColumn + 1;
    }
    const marker: DiagnosticMarker = {
      severity: severityOf(d.severity, enumValues),
      message: d.message ?? '',
      startLineNumber,
      startColumn,
      endLineNumber,
      endColumn
    };
    if (d.source) marker.source = d.source;
    if (d.code) marker.code = String(d.code);
    return marker;
  });
}

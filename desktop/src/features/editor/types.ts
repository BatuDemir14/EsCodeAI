export interface OpenEditorFile {
  relativePath: string;
  content: string;
  savedContent: string;
}

export interface DiffView {
  title: string;
  original: string;
  modified: string;
  language: string;
  pendingDiffId?: string;
}

export interface JumpToLine {
  path: string;
  line: number;
  seq: number;
}

export interface InlineEditResult {
  replacementCode: string;
  explanation: string;
}

export interface SelectionRange {
  startLine: number;
  endLine: number;
}

export interface EditorSelection {
  text: string;
  range: SelectionRange | null;
}

export interface SymbolReferences {
  symbol: string;
  hits: import('../../types/api').CodeSearchHit[];
}

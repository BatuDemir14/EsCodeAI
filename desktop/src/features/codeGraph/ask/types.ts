import type { CodeGraph, CodeGraphDirection } from '../types';

/** Outcome of a graph question; everything but `ok` comes with a Turkish message. */
export type CodeGraphAskStatus =
  'ok' | 'no-focus' | 'not-indexed' | 'no-match' | 'no-model' | 'model-offline' | 'model-error';

export type CodeGraphRelation = 'caller' | 'callee' | 'dependency' | 'consumer' | 'other';

/** One "connected to" entry: `nodeId` is null when the model named a file that is not in the graph. */
export interface CodeGraphAnswerLink {
  relation: CodeGraphRelation | string;
  nodeId: string | null;
  label: string;
  path: string;
  line: number;
  note: string | null;
}

/** The parsed answer. `structured` is false when the model answered in prose; `summary` is then its text. */
export interface CodeGraphAnswer {
  structured: boolean;
  summary: string;
  whatItDoes: string[];
  connections: CodeGraphAnswerLink[];
  /** The main call chain as node ids, in order. */
  flow: string[];
  /** Every graph file the answer refers to: what the drawing highlights. */
  nodeIds: string[];
  rawText: string;
  /** The model stopped at the output limit; "Devam et" asks it to go on. */
  truncated?: boolean;
}

export interface CodeGraphAskContextInfo {
  nodes: number;
  edges: number;
  snippets: number;
  skippedSecretFiles: number;
  truncated: boolean;
}

export interface CodeGraphAskResponse {
  status: CodeGraphAskStatus | string;
  message: string | null;
  answer: CodeGraphAnswer | null;
  graph: CodeGraph | null;
  context: CodeGraphAskContextInfo | null;
  providerId: string | null;
  providerName: string | null;
  modelId: string | null;
}

export interface CodeGraphAskTurn {
  question: string;
  answer: string;
}

export interface CodeGraphAskRequest {
  question: string;
  nodeId?: string;
  query?: string;
  depth?: number;
  direction?: CodeGraphDirection;
  providerId?: string;
  modelId?: string;
  history?: CodeGraphAskTurn[];
  /** The text of an answer cut off at the limit: the model goes on from there. */
  continueFrom?: string;
}

/** One server-sent event of a streamed question. */
export interface CodeGraphAskEvent {
  type: 'context' | 'delta' | 'done';
  text?: string | null;
  /** Handle (`N3`) → node id, to show file names in the text while it streams. */
  handles?: Record<string, string> | null;
  providerName?: string | null;
  modelId?: string | null;
  response?: CodeGraphAskResponse | null;
}

/** One question of the panel and what came back. */
export interface CodeGraphAskEntry {
  id: number;
  question: string;
  /** The file the question was about, if one was selected. */
  focusId: string | null;
  state: 'pending' | 'done' | 'cancelled';
  response: CodeGraphAskResponse | null;
  /** Answer text received so far (while streaming, and what was left when cancelled). */
  streamText: string;
  handles: Record<string, string>;
  /** `Date.now()` when the request started, for the elapsed seconds. */
  startedAt: number;
  modelLabel: string | null;
}

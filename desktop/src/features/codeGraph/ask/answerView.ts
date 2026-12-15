import { allNodes, nodeTitle } from '../graphData';
import type { CodeGraph } from '../types';
import type { CodeGraphAnswer, CodeGraphAnswerLink, CodeGraphAskEntry } from './types';

/** What the drawing emphasises for an answer: the files it refers to and the edges between them. */
export interface GraphHighlight {
  nodes: ReadonlySet<string>;
  /** `from\nto` of each highlighted edge. */
  edges: ReadonlySet<string>;
}

export const highlightEdgeKey = (from: string, to: string): string => `${from}\n${to}`;

/** The highlight of an answer over the graph on screen; null when it names none of its files. */
export function answerHighlight(
  graph: CodeGraph,
  answer: CodeGraphAnswer,
  focusId: string | null
): GraphHighlight | null {
  const onScreen = new Set(allNodes(graph).map((n) => n.id));
  const nodes = new Set<string>(
    [...answer.nodeIds, ...answer.flow, ...(focusId ? [focusId] : [])].filter((id) => onScreen.has(id))
  );
  if (nodes.size === 0) return null;
  const edges = new Set<string>();
  for (const edge of graph.edges) {
    if (nodes.has(edge.from) && nodes.has(edge.to)) edges.add(highlightEdgeKey(edge.from, edge.to));
  }
  return { nodes, edges };
}

export interface LinkGroup {
  title: string;
  links: CodeGraphAnswerLink[];
}

const USES = new Set(['callee', 'dependency']);
const USED_BY = new Set(['caller', 'consumer']);

/** "Neye bağlı" (what it uses), "Kim kullanıyor" (what uses it) and the rest; empty groups are left out. */
export function groupLinks(links: CodeGraphAnswerLink[]): LinkGroup[] {
  const groups: LinkGroup[] = [
    { title: 'Neye bağlı', links: links.filter((l) => USES.has(l.relation)) },
    { title: 'Kim kullanıyor', links: links.filter((l) => USED_BY.has(l.relation)) },
    { title: 'İlgili dosyalar', links: links.filter((l) => !USES.has(l.relation) && !USED_BY.has(l.relation)) }
  ];
  return groups.filter((g) => g.links.length > 0);
}

const RELATION_NAMES: Record<string, string> = {
  caller: 'çağırıyor',
  consumer: 'kullanıyor',
  callee: 'çağrılıyor',
  dependency: 'bağımlılık'
};

export const relationName = (relation: string): string => RELATION_NAMES[relation] ?? '';

/** The name of a node id in the graph (its declaration or file name), else the last part of the id. */
export function nodeLabel(graph: CodeGraph | null, id: string): string {
  const node = graph ? allNodes(graph).find((n) => n.id === id) : undefined;
  return node ? nodeTitle(node) : id.slice(id.lastIndexOf('/') + 1);
}

/** The action that fixes a failed question, if there is one. */
export function statusAction(status: string): 'index' | 'models' | null {
  if (status === 'not-indexed') return 'index';
  if (status === 'no-model' || status === 'model-offline' || status === 'model-error') return 'models';
  return null;
}

/** The answered questions as text for the agent chat's composer. */
export function formatForChat(entries: CodeGraphAskEntry[], graph: CodeGraph | null): string {
  const parts: string[] = ['Kod Grafiği soruları:'];
  for (const entry of entries) {
    const answer = entry.response?.answer;
    if (!answer) continue;
    const focus = entry.focusId ? ` (Seçili: ${nodeLabel(graph, entry.focusId)})` : '';
    parts.push('', `Soru${focus}: ${entry.question}`, `Yanıt: ${answer.summary}`);
    if (answer.whatItDoes.length > 0) parts.push('Ne yapıyor:', ...answer.whatItDoes.map((d) => `- ${d}`));
    if (answer.connections.length > 0) {
      parts.push('Bağlantılar:');
      for (const link of answer.connections) {
        const relation = relationName(link.relation);
        parts.push(`- ${link.label}${relation ? ` (${relation})` : ''}: ${link.path}:${link.line}`);
      }
    }
    if (answer.flow.length > 1) parts.push(`Akış: ${answer.flow.map((id) => nodeLabel(graph, id)).join(' → ')}`);
  }
  return parts.join('\n');
}

/** Replaces the prompt's file handles (`N30`, `` `N30` ``, `[N30]`) in streamed text with the files' paths in backticks. */
export function nameHandles(text: string, handles: Record<string, string>, graph: CodeGraph | null): string {
  if (!text || Object.keys(handles).length === 0) return text;
  const paths = new Map(graph ? allNodes(graph).map((n) => [n.id, n.path]) : []);
  return text.replace(/`?\[?\b(N\d{1,3})\b\]?`?/g, (match, handle: string) => {
    const id = handles[handle];
    const path = id ? (paths.get(id) ?? id.slice(id.indexOf(':') + 1)) : null;
    return path ? `\`${path}\`` : match;
  });
}

/** The graph file a path in an answer names (by path, by `root:path`, or by its end), if any. */
export function findNodeByPath(graph: CodeGraph | null, path: string) {
  if (!graph) return undefined;
  const wanted = path.replace(/\\/g, '/').toLowerCase();
  const nodes = allNodes(graph);
  return (
    nodes.find((n) => n.path.toLowerCase() === wanted || n.id.toLowerCase() === wanted) ??
    nodes.find((n) => n.path.toLowerCase().endsWith(`/${wanted}`) || wanted.endsWith(`/${n.path.toLowerCase()}`))
  );
}

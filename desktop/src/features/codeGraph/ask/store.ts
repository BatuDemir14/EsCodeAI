import { create } from 'zustand';
import { indexApi } from '../../../services/indexApi';
import { errorMessage } from '../../../shared/helpers/errors';
import { useSettingsStore } from '../../settings/store';
import { allNodes, mergeGraphs } from '../graphData';
import { currentGraphTarget, useCodeGraphStore } from '../store';
import type { CodeGraphAskEntry, CodeGraphAskResponse, CodeGraphAskTurn } from './types';

/** The panel keeps this many questions; older ones drop off the top. */
export const MAX_ENTRIES = 6;
/** Earlier questions sent along with a follow-up. */
const HISTORY_TURNS = 4;

export interface CodeGraphAskState {
  panelOpen: boolean;
  question: string;
  /** File picked in the drawing: the next question is about it ("Seçili: X"). */
  selectedId: string | null;
  entries: CodeGraphAskEntry[];
  /** A model picked for questions only; null uses the chat's current model. */
  model: { providerId: string; modelId: string } | null;

  togglePanel: () => void;
  closePanel: () => void;
  setQuestion: (question: string) => void;
  selectNode: (id: string | null) => void;
  setModel: (providerId: string, modelId: string) => void;
  ask: () => Promise<void>;
  clear: () => void;
}

/** The model a question goes to: the panel's own pick, else the chat's. */
export function askModel(): { providerId: string; modelId: string } {
  const own = useCodeGraphAskStore.getState().model;
  if (own) return own;
  const { selectedProviderId, selectedModelId } = useSettingsStore.getState();
  return { providerId: selectedProviderId, modelId: selectedModelId };
}

/** The answered question shown in the drawing: the newest one with an answer. */
export function latestAnswer(entries: CodeGraphAskEntry[]): CodeGraphAskEntry | null {
  for (let i = entries.length - 1; i >= 0; i--) {
    if (entries[i].response?.answer) return entries[i];
  }
  return null;
}

const failure = (message: string): CodeGraphAskResponse => ({
  status: 'transport-error',
  message,
  answer: null,
  graph: null,
  context: null,
  providerId: null,
  providerName: null,
  modelId: null
});

let entrySeq = 0;

export const useCodeGraphAskStore = create<CodeGraphAskState>((set, get) => ({
  panelOpen: false,
  question: '',
  selectedId: null,
  entries: [],
  model: null,

  togglePanel: () => set((s) => ({ panelOpen: !s.panelOpen })),
  closePanel: () => set({ panelOpen: false, selectedId: null }),
  setQuestion: (question) => set({ question }),
  selectNode: (selectedId) => set({ selectedId }),
  setModel: (providerId, modelId) => set({ model: { providerId, modelId } }),
  clear: () => set({ entries: [], question: '' }),

  ask: async () => {
    const question = get().question.trim();
    const target = currentGraphTarget();
    const { graph, depth, direction } = useCodeGraphStore.getState();
    if (!question || !target || get().entries.some((e) => e.state === 'pending')) return;

    const focusId = get().selectedId;
    const history: CodeGraphAskTurn[] = get()
      .entries.filter((e) => e.response?.answer)
      .slice(-HISTORY_TURNS)
      .map((e) => ({ question: e.question, answer: e.response!.answer!.summary }));
    const id = ++entrySeq;
    set((s) => ({
      question: '',
      entries: [...s.entries, { id, question, focusId, state: 'pending' as const, response: null }].slice(-MAX_ENTRIES)
    }));

    let response: CodeGraphAskResponse;
    try {
      response = await indexApi.ask(target, {
        question,
        ...(focusId ? { nodeId: focusId } : { query: graph?.query }),
        depth,
        direction,
        ...askModel(),
        history
      });
    } catch (err: unknown) {
      response = failure(`Sunucuya ulaşılamadı: ${errorMessage(err)}`);
    }

    // Files the answer refers to that are not drawn yet join the graph, so they can be highlighted.
    const current = useCodeGraphStore.getState().graph;
    if (response.answer && response.graph && current) {
      const known = new Set(allNodes(current).map((n) => n.id));
      if (response.answer.nodeIds.some((n) => !known.has(n))) {
        useCodeGraphStore.setState({ graph: mergeGraphs(current, response.graph) });
      }
    }

    set((s) => ({ entries: s.entries.map((e) => (e.id === id ? { ...e, state: 'done', response } : e)) }));
  }
}));

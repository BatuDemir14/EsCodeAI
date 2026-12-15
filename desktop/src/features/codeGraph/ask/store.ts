import { create } from 'zustand';
import { indexApi } from '../../../services/indexApi';
import { errorMessage } from '../../../shared/helpers/errors';
import { useSettingsStore } from '../../settings/store';
import { allNodes, mergeGraphs } from '../graphData';
import { currentGraphTarget, useCodeGraphStore } from '../store';
import type {
  CodeGraphAskEntry,
  CodeGraphAskEvent,
  CodeGraphAskRequest,
  CodeGraphAskResponse,
  CodeGraphAskTurn
} from './types';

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
  /** Asks the model to go on with an answer that was cut off at the output limit. */
  continueAnswer: (entryId: number) => Promise<void>;
  /** Stops the running question; its HTTP call (and the model call behind it) is aborted. */
  cancel: () => void;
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
/** The running question's abort handle. */
let running: { id: number; controller: AbortController } | null = null;

/** Streams one request into entry `id`; with `continueFrom`, the entry's text so far is kept in front. */
async function run(id: number, request: CodeGraphAskRequest): Promise<void> {
  const target = currentGraphTarget();
  if (!target) return;
  const controller = new AbortController();
  running = { id, controller };
  const patch = (change: (e: CodeGraphAskEntry) => Partial<CodeGraphAskEntry>) =>
    useCodeGraphAskStore.setState((s) => ({
      entries: s.entries.map((e) => (e.id === id ? { ...e, ...change(e) } : e))
    }));
  const onEvent = (event: CodeGraphAskEvent) => {
    if (event.type === 'context') {
      patch(() => ({
        handles: event.handles ?? {},
        modelLabel: [event.providerName, event.modelId].filter(Boolean).join(' · ') || null
      }));
    } else if (event.type === 'delta' && event.text) {
      const text = event.text;
      patch((e) => ({ streamText: e.streamText + text }));
    }
  };

  let response: CodeGraphAskResponse;
  try {
    response = await indexApi.askStream(target, request, onEvent, controller.signal);
  } catch (err: unknown) {
    if (controller.signal.aborted) {
      patch(() => ({ state: 'cancelled' }));
      return;
    }
    response = failure(`Sunucuya ulaşılamadı: ${errorMessage(err)}`);
  } finally {
    if (running?.id === id) running = null;
  }

  // Files the answer refers to that are not drawn yet join the graph, so they can be highlighted.
  const current = useCodeGraphStore.getState().graph;
  if (response.answer && response.graph && current) {
    const known = new Set(allNodes(current).map((n) => n.id));
    if (response.answer.nodeIds.some((n) => !known.has(n))) {
      useCodeGraphStore.setState({ graph: mergeGraphs(current, response.graph) });
    }
  }
  patch(() => ({ state: 'done', response }));
}

const busy = (entries: CodeGraphAskEntry[]) => entries.some((e) => e.state === 'pending');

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
  clear: () => {
    running?.controller.abort();
    set({ entries: [], question: '' });
  },
  cancel: () => running?.controller.abort(),

  ask: async () => {
    const question = get().question.trim();
    const { graph, depth, direction } = useCodeGraphStore.getState();
    if (!question || !currentGraphTarget() || busy(get().entries)) return;

    const focusId = get().selectedId;
    const history: CodeGraphAskTurn[] = get()
      .entries.filter((e) => e.response?.answer)
      .slice(-HISTORY_TURNS)
      .map((e) => ({ question: e.question, answer: e.response!.answer!.summary }));
    const id = ++entrySeq;
    const entry: CodeGraphAskEntry = {
      id,
      question,
      focusId,
      state: 'pending',
      response: null,
      streamText: '',
      handles: {},
      startedAt: Date.now(),
      modelLabel: null
    };
    set((s) => ({ question: '', entries: [...s.entries, entry].slice(-MAX_ENTRIES) }));

    await run(id, {
      question,
      ...(focusId ? { nodeId: focusId } : { query: graph?.query }),
      depth,
      direction,
      ...askModel(),
      history
    });
  },

  continueAnswer: async (entryId) => {
    const entry = get().entries.find((e) => e.id === entryId);
    const rawText = entry?.response?.answer?.rawText;
    if (!entry || !rawText || busy(get().entries)) return;
    const { graph, depth, direction } = useCodeGraphStore.getState();
    set((s) => ({
      entries: s.entries.map((e) =>
        e.id === entryId ? { ...e, state: 'pending', response: null, streamText: rawText, startedAt: Date.now() } : e
      )
    }));
    await run(entryId, {
      question: entry.question,
      ...(entry.focusId ? { nodeId: entry.focusId } : { query: graph?.query }),
      depth,
      direction,
      ...askModel(),
      continueFrom: rawText
    });
  }
}));

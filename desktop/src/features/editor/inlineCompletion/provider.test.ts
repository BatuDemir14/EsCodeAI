import type * as Monaco from 'monaco-editor';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { InlineCompletionResponse } from '../../../types/completion';
import { InlineCompletionController } from './controller';
import {
  buildRequest,
  createInlineCompletionsProvider,
  noteModelEdit,
  type InlineCompletionEnvironment
} from './provider';

const READ_ONLY_OPTION = 90;

/** Just enough of a Monaco text model over a string. */
function fakeModel(text: string) {
  const lines = text.split('\n');
  let version = 1;
  const offsetOf = (line: number, column: number) =>
    lines.slice(0, line - 1).reduce((n, l) => n + l.length + 1, 0) + column - 1;
  return {
    uri: { path: '/src/add.ts' },
    getLineCount: () => lines.length,
    getLineContent: (n: number) => lines[n - 1],
    getLineMaxColumn: (n: number) => lines[n - 1].length + 1,
    getValueLength: () => text.length,
    getLanguageId: () => 'typescript',
    getVersionId: () => version,
    isDisposed: () => false,
    bump: () => version++,
    getValueInRange: (r: Monaco.IRange) =>
      text.slice(offsetOf(r.startLineNumber, r.startColumn), offsetOf(r.endLineNumber, r.endColumn))
  };
}

type FakeModel = ReturnType<typeof fakeModel>;

function fakeMonaco(model: FakeModel, opts: { selectionEmpty?: boolean; readOnly?: boolean } = {}) {
  const editor = {
    getModel: () => model,
    getSelection: () => ({ isEmpty: () => opts.selectionEmpty ?? true }),
    getOption: (id: number) => (id === READ_ONLY_OPTION ? (opts.readOnly ?? false) : undefined)
  };
  return {
    editor: { getEditors: () => [editor], EditorOption: { readOnly: READ_ONLY_OPTION } },
    languages: {}
  } as unknown as Pick<typeof Monaco, 'editor' | 'languages'>;
}

const liveToken = { isCancellationRequested: false, onCancellationRequested: () => ({ dispose: () => undefined }) };
const position = (lineNumber: number, column: number) => ({ lineNumber, column }) as Monaco.Position;

function setup(env: Partial<InlineCompletionEnvironment> = {}, monacoOpts = {}, text = 'function add(a, b) {\n\n}') {
  const model = fakeModel(text);
  const fetchCompletion = vi.fn(async (): Promise<InlineCompletionResponse> => ({
    completion: '  return a + b;',
    status: 'ok'
  }));
  const controller = new InlineCompletionController({ fetchCompletion, debounceMs: () => 300 });
  const provider = createInlineCompletionsProvider(fakeMonaco(model, monacoOpts), controller, {
    isEnabled: () => true,
    isDiffView: () => false,
    activeFilePath: () => 'api:src/add.ts',
    openFiles: () => [],
    ...env
  });
  const run = (pos = position(2, 1)) =>
    provider.provideInlineCompletions(
      model as unknown as Monaco.editor.ITextModel,
      pos,
      {} as Monaco.languages.InlineCompletionContext,
      liveToken as unknown as Monaco.CancellationToken
    ) as Promise<Monaco.languages.InlineCompletions>;
  return { model, fetchCompletion, run, controller };
}

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe('inline completions provider', () => {
  it('shows the suggestion as ghost text at the cursor (Tab inserts exactly this item)', async () => {
    const { run, fetchCompletion } = setup();
    const pending = run();
    await vi.advanceTimersByTimeAsync(300);
    const result = await pending;

    expect(result.items).toEqual([
      {
        insertText: '  return a + b;',
        range: { startLineNumber: 2, startColumn: 1, endLineNumber: 2, endColumn: 1 }
      }
    ]);
    const sent = fetchCompletion.mock.calls[0] as unknown as [{ filePath: string; prefix: string; suffix: string }];
    expect(sent[0]).toMatchObject({ filePath: 'api:src/add.ts', prefix: 'function add(a, b) {\n', suffix: '\n}' });
  });

  it('sends no request at all while switched off', async () => {
    const fetchSpy = vi.fn();
    vi.stubGlobal('fetch', fetchSpy);
    const { run, fetchCompletion } = setup({ isEnabled: () => false });

    const result = await run();
    await vi.advanceTimersByTimeAsync(1000);

    expect(result.items).toEqual([]);
    expect(fetchCompletion).not.toHaveBeenCalled();
    expect(fetchSpy).not.toHaveBeenCalled();
    vi.unstubAllGlobals();
  });

  it.each([
    ['with a selection', {}, { selectionEmpty: false }],
    ['in a read-only editor', {}, { readOnly: true }],
    ['in the diff view', { isDiffView: () => true }, {}]
  ])('sends nothing %s', async (_name, env, monacoOpts) => {
    const { run, fetchCompletion } = setup(env, monacoOpts);
    const pending = run();
    await vi.advanceTimersByTimeAsync(1000);
    expect((await pending).items).toEqual([]);
    expect(fetchCompletion).not.toHaveBeenCalled();
  });

  it('sends nothing for a file over 1 MB', async () => {
    const { run, fetchCompletion } = setup({}, {}, 'x'.repeat(1024 * 1024 + 1));
    const pending = run(position(1, 2));
    await vi.advanceTimersByTimeAsync(1000);
    expect((await pending).items).toEqual([]);
    expect(fetchCompletion).not.toHaveBeenCalled();
  });

  it('sends nothing after one character typed inside a comment', async () => {
    const { run, model, fetchCompletion } = setup({}, {}, '// compute the to\nx');
    noteModelEdit(
      model as unknown as Monaco.editor.ITextModel,
      {
        changes: [{ rangeLength: 0, text: 'o' }]
      } as unknown as Monaco.editor.IModelContentChangedEvent
    );
    const pending = run(position(1, 18));
    await vi.advanceTimersByTimeAsync(1000);
    expect((await pending).items).toEqual([]);
    expect(fetchCompletion).not.toHaveBeenCalled();
  });

  it('drops an answer for text that changed while it was on the way', async () => {
    const { run, model } = setup();
    const pending = run();
    model.bump();
    await vi.advanceTimersByTimeAsync(300);
    expect((await pending).items).toEqual([]);
  });

  it('builds the request from the last 150 lines before and the first 50 after the cursor', () => {
    const text = Array.from({ length: 400 }, (_, i) => `l${i + 1}`).join('\n');
    const model = fakeModel(text) as unknown as Monaco.editor.ITextModel;

    const req = buildRequest(model, position(200, 3), 'src/big.ts', [{ relativePath: 'src/o.ts', content: 'o' }]);

    expect(req.prefix.split('\n')).toHaveLength(150);
    expect(req.prefix.startsWith('l51\n')).toBe(true);
    expect(req.prefix.endsWith('\nl2')).toBe(true);
    expect(req.suffix.startsWith('00\nl201')).toBe(true);
    expect(req.suffix.split('\n')).toHaveLength(51);
    expect(req.suffix.endsWith('l250')).toBe(true);
    expect(req.openTabSnippets).toEqual([{ filePath: 'src/o.ts', content: 'o' }]);
  });
});

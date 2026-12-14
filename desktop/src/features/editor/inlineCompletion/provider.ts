import type * as Monaco from 'monaco-editor';
import type { InlineCompletionRequest } from '../../../types/completion';
import { cursorWindow, openTabSnippets } from './context';
import type { InlineCompletionController } from './controller';
import { skipReason } from './rules';

/** What the provider reads from the app at request time (kept out of Monaco for testing). */
export interface InlineCompletionEnvironment {
  isEnabled: () => boolean;
  isDiffView: () => boolean;
  /** Path of the file in the active editor as the app names it ("root:path" in multi-root workspaces). */
  activeFilePath: () => string | null;
  openFiles: () => ReadonlyArray<{ relativePath: string; content: string }>;
}

type MonacoApi = Pick<typeof Monaco, 'editor' | 'languages'>;

const lastEditWasSingleChar = new WeakMap<Monaco.editor.ITextModel, boolean>();

/** Called on every content change of an editor model; feeds the "typing in a comment" rule. */
export function noteModelEdit(model: Monaco.editor.ITextModel, event: Monaco.editor.IModelContentChangedEvent): void {
  const [change] = event.changes;
  lastEditWasSingleChar.set(
    model,
    event.changes.length === 1 && change.rangeLength === 0 && change.text.length === 1 && change.text !== '\n'
  );
}

/** The request for the cursor position: 150 lines before, 50 after, plus short excerpts of other tabs. */
export function buildRequest(
  model: Monaco.editor.ITextModel,
  position: Monaco.Position,
  filePath: string,
  files: ReadonlyArray<{ relativePath: string; content: string }>
): InlineCompletionRequest {
  const window = cursorWindow(position.lineNumber, model.getLineCount());
  const prefix = model.getValueInRange({
    startLineNumber: window.startLine,
    startColumn: 1,
    endLineNumber: position.lineNumber,
    endColumn: position.column
  });
  const suffix = model.getValueInRange({
    startLineNumber: position.lineNumber,
    startColumn: position.column,
    endLineNumber: window.endLine,
    endColumn: model.getLineMaxColumn(window.endLine)
  });
  return {
    filePath,
    language: model.getLanguageId(),
    prefix,
    suffix,
    openTabSnippets: openTabSnippets(files, filePath)
  };
}

export function createInlineCompletionsProvider(
  monaco: MonacoApi,
  controller: InlineCompletionController,
  env: InlineCompletionEnvironment
): Monaco.languages.InlineCompletionsProvider {
  return {
    async provideInlineCompletions(model, position, _context, token) {
      const editor = monaco.editor.getEditors().find((e) => e.getModel() === model);
      const selection = editor?.getSelection();
      const filePath = env.activeFilePath() ?? model.uri.path.replace(/^\//, '');
      const reason = skipReason({
        enabled: env.isEnabled(),
        filePath,
        hasSelection: Boolean(selection && !selection.isEmpty()),
        readOnly: !editor || Boolean(editor.getOption(monaco.editor.EditorOption.readOnly)),
        isDiffView: env.isDiffView(),
        fileLength: model.getValueLength(),
        lineBeforeCursor: model.getLineContent(position.lineNumber).slice(0, position.column - 1),
        lastEditWasSingleChar: lastEditWasSingleChar.get(model) ?? false
      });
      if (reason) {
        if (reason === 'disabled') controller.dismiss();
        return { items: [] };
      }

      const version = model.getVersionId();
      const text = await controller.complete(buildRequest(model, position, filePath, env.openFiles()), token);
      // An answer for older text is never shown.
      if (!text || token.isCancellationRequested || model.isDisposed() || model.getVersionId() !== version) {
        return { items: [] };
      }
      return {
        items: [
          {
            insertText: text,
            range: {
              startLineNumber: position.lineNumber,
              startColumn: position.column,
              endLineNumber: position.lineNumber,
              endColumn: position.column
            }
          }
        ]
      };
    },
    freeInlineCompletions() {
      // Nothing to release: items are plain strings.
    }
  };
}

let registration: Monaco.IDisposable | null = null;

/** Registers the provider for every language once per app (Tab accepts, Esc dismisses, Ctrl/Cmd+→ accepts a word). */
export function ensureInlineCompletionsRegistered(
  monaco: MonacoApi,
  controller: InlineCompletionController,
  env: InlineCompletionEnvironment
): void {
  if (registration) return;
  registration = monaco.languages.registerInlineCompletionsProvider(
    { pattern: '**' },
    createInlineCompletionsProvider(monaco, controller, env)
  );
}

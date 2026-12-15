const LANGUAGE_BY_EXTENSION: Record<string, string> = {
  ts: 'typescript',
  tsx: 'typescript',
  js: 'javascript',
  jsx: 'javascript',
  mjs: 'javascript',
  cjs: 'javascript',
  cs: 'csharp',
  py: 'python',
  json: 'json',
  md: 'markdown',
  markdown: 'markdown',
  mdx: 'markdown',
  mdown: 'markdown',
  mkd: 'markdown',
  html: 'html',
  htm: 'html',
  css: 'css',
  scss: 'scss',
  less: 'less',
  sql: 'sql',
  yml: 'yaml',
  yaml: 'yaml',
  xml: 'xml',
  csproj: 'xml',
  sh: 'shell',
  ps1: 'powershell',
  txt: 'plaintext'
};

/** Agent plan documents: Markdown files under the workspace's `plans/` folder (either slash, any case). */
const PLAN_FILE_PATTERN = /^plans\/.+\.md$/i;

/** Forward-slash form of a workspace path: Windows paths and explorer addresses may use backslashes. */
export function toForwardSlashes(path: string): string {
  return path.replace(/\\/g, '/');
}

/** Lower-case extension of the file name (not of a dotted folder name), or '' when it has none. */
function extensionOf(filePath: string): string {
  const name = toForwardSlashes(filePath).split('/').pop() ?? '';
  const dot = name.lastIndexOf('.');
  return dot > 0 ? name.slice(dot + 1).toLowerCase() : '';
}

/** Monaco language id for a file, by extension. */
export function detectLanguage(filePath: string): string {
  return LANGUAGE_BY_EXTENSION[extensionOf(filePath)] ?? 'plaintext';
}

/** True for Markdown documents, which the editor can show as a rendered preview. */
export function isMarkdownPath(filePath: string): boolean {
  return detectLanguage(filePath) === 'markdown';
}

/** True for an agent plan file (`plans/*.md`), whatever slash style the path uses. */
export function isPlanPath(filePath: string): boolean {
  return PLAN_FILE_PATTERN.test(toForwardSlashes(filePath));
}

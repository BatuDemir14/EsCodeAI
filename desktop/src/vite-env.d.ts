/// <reference types="vite/client" />
interface ImportMetaEnv {
  /** Dev server only: API session token for a UI opened in a plain browser. Ignored by production builds. */
  readonly VITE_ESCODE_API_TOKEN?: string;
}
declare module 'monaco-editor/esm/vs/editor/editor.worker?worker' {
  const worker: new () => Worker;
  export default worker;
}
declare module 'monaco-editor/esm/vs/language/json/json.worker?worker' {
  const worker: new () => Worker;
  export default worker;
}
declare module 'monaco-editor/esm/vs/language/css/css.worker?worker' {
  const worker: new () => Worker;
  export default worker;
}
declare module 'monaco-editor/esm/vs/language/html/html.worker?worker' {
  const worker: new () => Worker;
  export default worker;
}
declare module 'monaco-editor/esm/vs/language/typescript/ts.worker?worker' {
  const worker: new () => Worker;
  export default worker;
}

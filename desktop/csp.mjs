// Content-Security-Policy of the built (packaged) UI, added to dist/index.html by the Vite plugin below. The dev
// server does not get it: Vite's HMR client and React Fast Refresh need inline scripts and a WebSocket.
//
// Every source, and why it is needed:
const DIRECTIVES = [
  // Nothing is allowed unless listed below.
  ['default-src', "'none'"],
  // The bundled JavaScript only. No inline scripts, no eval (Monaco's ESM build and xterm need neither).
  ['script-src', "'self'"],
  // Monaco language workers are separate files in dist/assets (see src/features/editor/monacoSetup.ts).
  ['worker-src', "'self'"],
  // Bundled CSS, plus inline styles: Monaco and xterm inject <style> elements and style attributes at run time.
  ['style-src', "'self'", "'unsafe-inline'"],
  // Bundled images; data: for Monaco / codicon glyphs; data: and blob: for pasted image attachments in the chat.
  ['img-src', "'self'", 'data:', 'blob:'],
  // The codicon font (bundled; small fonts are inlined by Vite as data:).
  ['font-src', "'self'", 'data:'],
  // The local backend only. Its port is chosen at start-up (5188 or a free one), so any loopback port is allowed;
  // the main process only ever hands out a loopback URL. (Chromium rejects `http://[::1]:*` as a CSP source, so an
  // IPv6 ESCODE_API_URL is not supported with the built UI.)
  ['connect-src', 'http://127.0.0.1:*', 'http://localhost:*'],
  // No plugins, frames, forms or <base> rewriting.
  ['object-src', "'none'"],
  ['frame-src', "'none'"],
  ['form-action', "'none'"],
  ['base-uri', "'none'"]
];

export const PACKAGED_CSP = DIRECTIVES.map((parts) => parts.join(' ')).join('; ');

export function cspMetaTag(policy = PACKAGED_CSP) {
  return `<meta http-equiv="Content-Security-Policy" content="${policy}" />`;
}

/** Vite plugin: inserts the CSP as the first element of <head> in production builds only. */
export function packagedCspPlugin(policy = PACKAGED_CSP) {
  return {
    name: 'escode-packaged-csp',
    apply: 'build',
    transformIndexHtml(html) {
      if (!/<head>/i.test(html)) throw new Error('index.html has no <head> for the Content-Security-Policy');
      return html.replace(/<head>/i, `<head>\n    ${cspMetaTag(policy)}`);
    }
  };
}

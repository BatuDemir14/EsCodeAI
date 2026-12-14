// Security settings of the main window. Kept free of Electron imports so they can be unit tested.

/**
 * webPreferences of the main window. The preload script only uses contextBridge and ipcRenderer, so the renderer
 * runs fully sandboxed: no Node.js, isolated preload world, no <webview>, no mixed content.
 */
function mainWindowWebPreferences(preloadPath) {
  return {
    preload: preloadPath,
    contextIsolation: true,
    sandbox: true,
    nodeIntegration: false,
    nodeIntegrationInWorker: false,
    nodeIntegrationInSubFrames: false,
    webSecurity: true,
    allowRunningInsecureContent: false,
    webviewTag: false,
    navigateOnDragDrop: false,
    spellcheck: false
  };
}

/** The only permission the UI uses: writing copied text to the clipboard ("Copy" buttons). Everything else is denied. */
const ALLOWED_PERMISSIONS = new Set(['clipboard-sanitized-write']);

function isPermissionAllowed(permission, requestingUrl, isTrustedUrl) {
  return ALLOWED_PERMISSIONS.has(permission) && isTrustedUrl(requestingUrl);
}

/** A navigation is allowed only to the app's own page (a reload); links never replace the UI. */
function isNavigationAllowed(targetUrl, isTrustedUrl) {
  return isTrustedUrl(targetUrl);
}

module.exports = { mainWindowWebPreferences, isPermissionAllowed, isNavigationAllowed, ALLOWED_PERMISSIONS };

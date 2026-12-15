export const DEFAULT_SIDEBAR_WIDTH = 270;
export const DEFAULT_CHAT_WIDTH = 430;
export const DEFAULT_DOCK_HEIGHT = 230;

export function clampSidebarWidth(candidate: number, viewportWidth: number, visibleChatWidth: number): number {
  const max = Math.max(240, viewportWidth - visibleChatWidth - 280);
  return Math.min(max, Math.max(175, candidate));
}

export function clampChatWidth(candidate: number, viewportWidth: number, visibleSidebarWidth: number): number {
  const max = Math.max(320, viewportWidth - visibleSidebarWidth - 270);
  return Math.min(max, Math.max(270, candidate));
}

export function clampDockHeight(candidate: number, viewportHeight: number): number {
  const max = Math.max(180, viewportHeight - 170);
  return Math.min(max, Math.max(100, candidate));
}

export function wideChatTarget(viewportWidth: number): number {
  return Math.min(760, Math.max(580, Math.floor(viewportWidth * 0.48)));
}

export function maximizedDockTarget(viewportHeight: number): number {
  return Math.max(440, Math.floor(viewportHeight * 0.62));
}

export function isDockMaximized(dockHeight: number, viewportHeight: number): boolean {
  return dockHeight >= Math.max(420, viewportHeight * 0.55);
}

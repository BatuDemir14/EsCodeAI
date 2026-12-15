import { useCallback } from 'react';
import type React from 'react';
import { clampChatWidth, clampDockHeight, clampSidebarWidth } from '../layoutMath';
import { useLayoutStore, type DragTarget } from '../layoutStore';

/** Returns a mouse-down handler that drags one of the pane splitters (sidebar, chat, bottom dock). */
export function usePaneResize() {
  return useCallback((target: DragTarget, e: React.MouseEvent) => {
    e.preventDefault();
    const layout = useLayoutStore.getState();
    const startX = e.clientX;
    const startY = e.clientY;
    const startSidebarW = layout.sidebarWidth;
    const startChatW = layout.chatWidth;
    const startDockH = layout.bottomDockHeight;
    const visibleChatW = layout.showChatPane ? layout.chatWidth : 0;
    const visibleSidebarW = layout.showSidebar ? layout.sidebarWidth : 0;

    layout.setActiveDragTarget(target);
    document.body.classList.add(target === 'dock' ? 'resizing-row' : 'resizing-col');

    const onMouseMove = (ev: MouseEvent) => {
      if (target === 'sidebar') {
        layout.setSidebarWidth(
          clampSidebarWidth(startSidebarW + (ev.clientX - startX), window.innerWidth, visibleChatW)
        );
      } else if (target === 'chat') {
        layout.setChatWidth(clampChatWidth(startChatW - (ev.clientX - startX), window.innerWidth, visibleSidebarW));
      } else {
        layout.setBottomDockHeight(clampDockHeight(startDockH - (ev.clientY - startY), window.innerHeight));
      }
    };

    const onMouseUp = () => {
      layout.setActiveDragTarget(null);
      document.body.classList.remove('resizing-col', 'resizing-row');
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mouseup', onMouseUp);
    };

    window.addEventListener('mousemove', onMouseMove);
    window.addEventListener('mouseup', onMouseUp);
  }, []);
}

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetStores } from '../test/resetStores';
import { clampChatWidth, clampDockHeight, clampSidebarWidth, DEFAULT_CHAT_WIDTH } from './layoutMath';
import { useLayoutStore } from './layoutStore';

beforeEach(() => resetStores());
afterEach(() => vi.unstubAllGlobals());

describe('layoutStore', () => {
  it('activateSidebarTab switches tabs and collapses the sidebar when the active tab is clicked again', () => {
    const { activateSidebarTab } = useLayoutStore.getState();

    activateSidebarTab('git');
    expect(useLayoutStore.getState()).toMatchObject({ sidebarTab: 'git', showSidebar: true });

    activateSidebarTab('git');
    expect(useLayoutStore.getState().showSidebar).toBe(false);

    activateSidebarTab('git');
    expect(useLayoutStore.getState().showSidebar).toBe(true);
  });

  it('toggleChatWide widens the chat pane and restores the previous width', () => {
    vi.stubGlobal('innerWidth', 1440);
    useLayoutStore.setState({ chatWidth: 450 });

    useLayoutStore.getState().toggleChatWide();
    expect(useLayoutStore.getState().chatWidth).toBe(691);

    useLayoutStore.getState().toggleChatWide();
    expect(useLayoutStore.getState().chatWidth).toBe(450);
  });

  it('openSettings / closeSettings control the settings dialog category', () => {
    useLayoutStore.getState().openSettings('models');
    expect(useLayoutStore.getState().settingsModalCat).toBe('models');
    useLayoutStore.getState().closeSettings();
    expect(useLayoutStore.getState().settingsModalCat).toBeNull();
  });
});

describe('layoutMath', () => {
  it('clamps pane sizes to their minimum', () => {
    expect(clampSidebarWidth(10, 1440, DEFAULT_CHAT_WIDTH)).toBeGreaterThan(10);
    expect(clampChatWidth(10, 1440, 270)).toBeGreaterThan(10);
    expect(clampDockHeight(1, 900)).toBeGreaterThan(1);
  });

  it('never lets the chat pane exceed the space left by the sidebar', () => {
    expect(clampChatWidth(5000, 1440, 270)).toBeLessThanOrEqual(1440 - 270);
  });
});

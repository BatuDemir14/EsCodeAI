import { beforeEach, describe, expect, it } from 'vitest';
import { resetStores } from '../../test/resetStores';
import { AGENT_TAB_ID, MAX_PTY_TABS, usePtyTabsStore } from './ptyStore';

const api = { name: 'api', path: '/ws/api' };
const mobil = { name: 'mobil', path: '/ws/mobil' };
const state = () => usePtyTabsStore.getState();
const names = () => state().tabs.map((t) => t.name);

beforeEach(resetStores);

describe('terminal tab state', () => {
  it('starts without tabs', () => {
    expect(state().tabs).toEqual([]);
    expect(state().activeTabId).toBe('');
  });

  it('adding a tab opens it in the chosen root and makes it active', () => {
    const first = state().addTab(api);
    const second = state().addTab(mobil);

    expect(state().tabs).toMatchObject([
      { id: first, name: 'terminal 1', rootPath: '/ws/api', rootName: 'api', status: 'starting' },
      { id: second, name: 'terminal 2', rootPath: '/ws/mobil', rootName: 'mobil', status: 'starting' }
    ]);
    expect(state().activeTabId).toBe(second);
  });

  it('switches the active tab, also to the Agent tab, and ignores unknown ids', () => {
    const first = state().addTab(api)!;
    state().addTab(api);

    state().setActiveTab(first);
    expect(state().activeTabId).toBe(first);
    state().setActiveTab(AGENT_TAB_ID);
    expect(state().activeTabId).toBe(AGENT_TAB_ID);
    state().setActiveTab('nope');
    expect(state().activeTabId).toBe(AGENT_TAB_ID);
  });

  it('closing the active tab activates its left neighbour', () => {
    const [a, b, c] = [state().addTab(api)!, state().addTab(api)!, state().addTab(api)!];

    state().closeTab(c);
    expect(state().activeTabId).toBe(b);
    state().setActiveTab(a);
    state().closeTab(a);
    expect(state().activeTabId).toBe(b);
    expect(state().tabs.map((t) => t.id)).toEqual([b]);
  });

  it('closing a background tab keeps the active one', () => {
    const a = state().addTab(api)!;
    const b = state().addTab(api)!;
    state().closeTab(a);
    expect(state().activeTabId).toBe(b);
    state().closeTab('nope');
    expect(state().tabs).toHaveLength(1);
  });

  it('closing the last tab leaves the Agent tab active, and numbers are not reused', () => {
    const only = state().addTab(api)!;
    state().closeTab(only);
    expect(state().tabs).toEqual([]);
    expect(state().activeTabId).toBe(AGENT_TAB_ID);

    state().addTab(api);
    expect(names()).toEqual(['terminal 2']);
  });

  it('renames a tab, trimming and capping the name, and keeps the old name for an empty one', () => {
    const id = state().addTab(api)!;
    state().renameTab(id, '  dev server  ');
    expect(names()).toEqual(['dev server']);
    state().renameTab(id, '   ');
    expect(names()).toEqual(['dev server']);
    state().renameTab(id, 'x'.repeat(100));
    expect(names()[0]).toHaveLength(40);
  });

  it('caps the number of tabs', () => {
    for (let i = 0; i < MAX_PTY_TABS; i++) expect(state().addTab(api)).not.toBeNull();
    const active = state().activeTabId;
    expect(state().addTab(api)).toBeNull();
    expect(state().tabs).toHaveLength(MAX_PTY_TABS);
    expect(state().activeTabId).toBe(active);
  });

  it('tracks the status of the shell behind a tab', () => {
    const id = state().addTab(api)!;
    state().setTabStatus(id, 'running');
    expect(state().tabs[0].status).toBe('running');
    state().setTabStatus(id, 'exited', { exitCode: 3 });
    expect(state().tabs[0]).toMatchObject({ status: 'exited', exitCode: 3 });
  });
});

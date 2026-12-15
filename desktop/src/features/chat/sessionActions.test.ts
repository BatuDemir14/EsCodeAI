import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeSession } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import type { ChatMessage } from '../../types/api';
import { useWorkspaceStore } from '../explorer/store';
import { sortSessions } from './sessionActions';
import { useChatStore } from './store';
import { readTab } from './tabs/tabAccess';

const chat = () => useChatStore.getState();
const msg = (id: string, role: string, content: string) =>
  ({ id, sessionId: 'orig', role, content, createdAtUtc: '2026-01-01T00:00:00Z' }) as ChatMessage;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useWorkspaceStore.setState({ workspacePath: '/ws', listChatSessions: vi.fn().mockResolvedValue([]) });
});

describe('session management actions', () => {
  it('fork opens the new session in a new tab with the user message in the composer; the original tab stays', async () => {
    const original = makeSession({
      id: 'orig',
      title: 'Ana',
      permissionMode: 'accept_edits',
      messages: [msg('u1', 'user', 'ilk'), msg('a1', 'assistant', 'yanıt'), msg('u2', 'user', 'ikinci soru')]
    });
    const fork = makeSession({
      id: 'fork',
      title: 'Ana (dal)',
      forkedFromSessionId: 'orig',
      permissionMode: 'accept_edits',
      messages: [msg('x1', 'user', 'ilk'), msg('x2', 'assistant', 'yanıt')]
    });
    const call = vi
      .spyOn(apiClient, 'forkChatSession')
      .mockResolvedValue({ status: 'Forked', session: fork, prompt: 'ikinci soru' });
    useChatStore.setState({ activeSession: original });
    const firstTab = chat().activeTabId;

    await chat().forkFromMessage('u2');

    expect(call).toHaveBeenCalledWith('orig', 'u2');
    expect(chat().activeTabId).not.toBe(firstTab);
    expect(chat().activeSession).toEqual(fork);
    expect(chat().permissionMode).toBe('accept_edits');
    expect(chat().externalPromptInsert).toBe('ikinci soru');
    expect(readTab(chat(), firstTab)?.activeSession).toEqual(original);
    expect(useToastStore.getState().message).toContain('Dosyalar geri alınmadı');
  });

  it('a refused fork leaves the tabs alone and says so', async () => {
    vi.spyOn(apiClient, 'forkChatSession').mockResolvedValue({ status: 'MessageNotFound' });
    useChatStore.setState({ activeSession: makeSession({ id: 'orig' }) });

    await chat().forkFromMessage('nope');

    expect(chat().tabOrder).toHaveLength(1);
    expect(useToastStore.getState().message).toBe('Bu mesajdan dallanılamadı.');
  });

  it('does not fork while a turn is running', async () => {
    const call = vi.spyOn(apiClient, 'forkChatSession');
    useChatStore.setState({ activeSession: makeSession({ id: 'orig' }), isStreaming: true });

    await chat().forkFromMessage('u1');

    expect(call).not.toHaveBeenCalled();
  });

  it('rename updates the list and every tab that shows the session, without reordering', async () => {
    vi.spyOn(apiClient, 'renameChatSession').mockResolvedValue({ id: 's1', title: 'Yeni' });
    useChatStore.setState({
      sessions: [makeSession({ id: 's2', updatedAtUtc: '2026-02-01T00:00:00Z' }), makeSession({ id: 's1' })],
      activeSession: makeSession({ id: 's1', title: 'Eski' })
    });
    const tab = chat().activeTabId;
    chat().openTab();

    expect(await chat().renameSession('s1', '  Yeni ')).toBe(true);
    expect(await chat().renameSession('s1', '   ')).toBe(false);

    expect(chat().sessions.map((s) => [s.id, s.title])).toEqual([
      ['s2', 'Session'],
      ['s1', 'Yeni']
    ]);
    expect(readTab(chat(), tab)?.activeSession?.title).toBe('Yeni');
  });

  it('a failed rename keeps the old title and shows the error', async () => {
    vi.spyOn(apiClient, 'renameChatSession').mockRejectedValue(new Error('boom'));
    useChatStore.setState({ sessions: [makeSession({ id: 's1', title: 'Eski' })] });

    expect(await chat().renameSession('s1', 'Yeni')).toBe(false);

    expect(chat().sessions[0].title).toBe('Eski');
    expect(useToastStore.getState().message).toContain('boom');
  });

  it('pinning puts the session first; the list stays ordered as the backend orders it', async () => {
    vi.spyOn(apiClient, 'setChatSessionPinned').mockResolvedValue({ id: 'old', isPinned: true });
    useChatStore.setState({
      sessions: [
        makeSession({ id: 'new', updatedAtUtc: '2026-03-01T00:00:00Z' }),
        makeSession({ id: 'old', updatedAtUtc: '2026-01-01T00:00:00Z' })
      ]
    });

    await chat().togglePinned('old');

    expect(chat().sessions.map((s) => [s.id, !!s.isPinned])).toEqual([
      ['old', true],
      ['new', false]
    ]);
    expect(
      sortSessions([makeSession({ id: 'b', updatedAtUtc: '2' }), makeSession({ id: 'a', updatedAtUtc: '3' })]).map(
        (s) => s.id
      )
    ).toEqual(['a', 'b']);
  });
});

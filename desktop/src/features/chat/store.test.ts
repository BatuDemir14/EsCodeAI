import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeApproval, makeSession, makeSettings, makeTool } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import type { AgentStreamEvent } from '../../types/api';
import { useSettingsStore } from '../settings/store';
import { useChatStore } from './store';

type OnEvent = (evt: AgentStreamEvent) => void;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('chatStore', () => {
  it('sendMessage queues the prompt while a turn is streaming', () => {
    const stream = vi.spyOn(apiClient, 'streamChatTurn');
    useChatStore.setState({ isStreaming: true });

    useChatStore.getState().sendMessage('second', []);

    expect(useChatStore.getState().queuedPrompts).toEqual(['second']);
    expect(stream).not.toHaveBeenCalled();
  });

  it('drainQueue sends the oldest queued prompt once streaming has stopped', () => {
    const stream = vi.spyOn(apiClient, 'streamChatTurn').mockResolvedValue(undefined);
    useChatStore.setState({ queuedPrompts: ['a', 'b'], isStreaming: true });

    expect(useChatStore.getState().drainQueue()).toBe(false);
    useChatStore.setState({ isStreaming: false });
    expect(useChatStore.getState().drainQueue()).toBe(true);

    expect(useChatStore.getState().queuedPrompts).toEqual(['b']);
    expect(stream.mock.calls[0][0]).toMatchObject({ userPrompt: 'a', attachedFiles: [] });
  });

  it('executeTurn applies stream events, then reloads the session from the backend', async () => {
    const saved = makeSession({ id: 'srv-1', title: 'from server' });
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue(saved);
    vi.spyOn(apiClient, 'getChatSessions').mockResolvedValue([saved]);
    let duringStream: ReturnType<typeof useChatStore.getState> | undefined;
    vi.spyOn(apiClient, 'streamChatTurn').mockImplementation(async (_payload, onEvent: OnEvent) => {
      onEvent({ type: 'session', text: 'srv-1' });
      onEvent({ type: 'tool_start', tool: makeTool({ callId: 'c1' }) });
      onEvent({ type: 'usage', promptTokens: 10, completionTokens: 5 });
      duringStream = useChatStore.getState();
    });

    await useChatStore.getState().executeTurn('merhaba dünya', []);

    expect(duringStream).toMatchObject({ isStreaming: true, resolvedSessionId: 'srv-1' });
    expect(duringStream?.activeSession).toMatchObject({ id: 'srv-1', title: 'merhaba dünya' });
    expect(duringStream?.streamingTools).toHaveLength(1);
    const after = useChatStore.getState();
    expect(after.isStreaming).toBe(false);
    expect(after.activeSession).toEqual(saved);
    expect(after.sessions).toEqual([saved]);
    expect(after.sessionTokenTotal).toBe(15);
  });

  it('executeTurn shows the agent error as a toast and leaves the streaming state', async () => {
    vi.spyOn(apiClient, 'streamChatTurn').mockImplementation(async (_payload, onEvent: OnEvent) => {
      onEvent({ type: 'error', text: 'Connection refused (127.0.0.1:1234)' });
    });

    await useChatStore.getState().executeTurn('merhaba', []);

    expect(useToastStore.getState().message).toBe('Agent Error: Connection refused (127.0.0.1:1234)');
    expect(useChatStore.getState().isStreaming).toBe(false);
  });

  it('executeTurn reports a transport failure as a stream error toast', async () => {
    vi.spyOn(apiClient, 'streamChatTurn').mockRejectedValue(new Error('network down'));

    await useChatStore.getState().executeTurn('x', []);

    expect(useToastStore.getState().message).toBe('Stream Error: network down');
    expect(useChatStore.getState().isStreaming).toBe(false);
  });

  it('resolveTerminalApproval removes the approval and reloads settings for allow_always', async () => {
    const resolve = vi.spyOn(apiClient, 'resolveTerminalApproval').mockResolvedValue(undefined as never);
    const reloaded = makeSettings({ terminalApprovalPolicy: 'auto_all' });
    vi.spyOn(apiClient, 'getSettings').mockResolvedValue(reloaded);
    useChatStore.setState({
      pendingTerminalApprovals: [makeApproval({ approvalId: 'a' }), makeApproval({ approvalId: 'b' })]
    });

    await useChatStore.getState().resolveTerminalApproval('a', 'allow_always');

    expect(resolve).toHaveBeenCalledWith('a', 'allow_always');
    expect(useChatStore.getState().pendingTerminalApprovals.map((x) => x.approvalId)).toEqual(['b']);
    expect(useSettingsStore.getState().settings).toEqual(reloaded);
  });

  it('deleteAllSessions deletes every session and clears the active one', async () => {
    const del = vi.spyOn(apiClient, 'deleteChatSession').mockResolvedValue(undefined as never);
    useChatStore.setState({
      sessions: [makeSession({ id: '1' }), makeSession({ id: '2' })],
      activeSession: makeSession({ id: '1' })
    });

    await useChatStore.getState().deleteAllSessions();

    expect(del).toHaveBeenCalledTimes(2);
    expect(useChatStore.getState()).toMatchObject({ sessions: [], activeSession: null });
  });

  it('insertIntoPrompt reveals the chat pane and hands the text to the composer', () => {
    useLayoutStore.setState({ showChatPane: false });

    useChatStore.getState().insertIntoPrompt('@src/a.ts');

    expect(useLayoutStore.getState().showChatPane).toBe(true);
    expect(useChatStore.getState().externalPromptInsert).toBe('@src/a.ts');
  });

  it('buildPlan rejects paths outside plans/', async () => {
    const stream = vi.spyOn(apiClient, 'streamChatTurn');

    await useChatStore.getState().buildPlan('src/evil.md');

    expect(stream).not.toHaveBeenCalled();
    expect(useToastStore.getState().message).toContain('plans/');
  });
});

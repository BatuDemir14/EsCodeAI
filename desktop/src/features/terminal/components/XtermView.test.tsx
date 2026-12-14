import { render, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeFakePtyBridge, stubMatchMedia } from '../../../test/fakePtyBridge';
import { resetStores } from '../../../test/resetStores';
import { terminalRuntime } from '../pty/runtime';
import { usePtyTabsStore } from '../ptyStore';
import XtermView from './XtermView';

// These tests run the real xterm.js emulator (DOM renderer) inside jsdom.
let fake: ReturnType<typeof makeFakePtyBridge>;
const rows = (container: HTMLElement) => container.querySelector('.xterm-rows')?.textContent ?? '';

async function mount() {
  const tabId = usePtyTabsStore.getState().addTab({ name: 'api', path: '/ws/api' })!;
  const onSelectText = vi.fn();
  const view = render(
    <div data-theme="dark">
      <XtermView tabId={tabId} cwd="/ws/api" visible onSelectText={onSelectText} />
    </div>
  );
  await waitFor(() => expect(usePtyTabsStore.getState().tabs[0].status).toBe('running'));
  return { ...view, tabId };
}

beforeEach(() => {
  resetStores();
  stubMatchMedia();
  fake = makeFakePtyBridge();
  fake.install();
  return () => {
    delete window.escodeDesktop;
  };
});

describe('XtermView', () => {
  it('starts a shell in the tab folder and marks the tab as running', async () => {
    await mount();
    expect(fake.bridge.create).toHaveBeenCalledTimes(1);
    expect(fake.bridge.create.mock.calls[0][0]).toMatchObject({ cwd: '/ws/api' });
  });

  it('renders shell output as text, never as HTML, and acknowledges it', async () => {
    const { container } = await mount();
    const hostile = '<img src=x onerror="window.__pwned = true"><script>window.__pwned = true</script>';

    fake.emitData('session-1', `${hostile}\r\n\x1b[31mred\x1b[0m`);

    await waitFor(() => expect(rows(container)).toContain('red'));
    expect(rows(container)).toContain('<img src=x');
    expect(container.querySelector('img, script, iframe')).toBeNull();
    expect((window as unknown as { __pwned?: boolean }).__pwned).toBeUndefined();
    expect(fake.bridge.ack).toHaveBeenCalledWith('session-1', expect.any(Number));
  });

  it('does not turn OSC 8 hyperlinks or OSC 52 clipboard writes into anything actionable', async () => {
    const { container } = await mount();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    const clipboardWrite = vi.fn();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: clipboardWrite }, configurable: true });

    fake.emitData('session-1', '\x1b]8;;https://evil.example\x07click me\x1b]8;;\x07 \x1b]52;c;ZXZpbA==\x07done');

    await waitFor(() => expect(rows(container)).toContain('done'));
    expect(container.querySelector('a')).toBeNull();
    expect(open).not.toHaveBeenCalled();
    expect(clipboardWrite).not.toHaveBeenCalled();
  });

  it('offers the last command output to the dock header', async () => {
    const { tabId } = await mount();
    fake.emitData('session-1', '$ npm test\r\n2 failed\r\n$ ');
    await waitFor(() => expect(terminalRuntime.get(tabId)?.getLastCommandOutput()).toContain('2 failed'));
  });

  it('reports a shell that could not be started', async () => {
    fake.bridge.create.mockRejectedValueOnce(new Error('outside the workspace'));
    const tabId = usePtyTabsStore.getState().addTab({ name: 'x', path: '/etc' })!;
    const { container } = render(<XtermView tabId={tabId} cwd="/etc" visible onSelectText={() => {}} />);

    await waitFor(() => expect(usePtyTabsStore.getState().tabs[0].status).toBe('failed'));
    await waitFor(() => expect(rows(container)).toContain('outside the workspace'));
  });

  it('kills the shell when the view is removed', async () => {
    const { unmount, tabId } = await mount();
    unmount();
    expect(fake.bridge.kill).toHaveBeenCalledWith('session-1');
    expect(fake.listenerCount()).toBe(0);
    expect(terminalRuntime.get(tabId)).toBeUndefined();
  });
});

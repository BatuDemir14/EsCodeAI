import { useCallback, useEffect, useState } from 'react';
import type { UpdateStatus } from '../../types/desktopUpdates';
import { useChatStore } from '../chat/store';
import { anyTabStreaming } from '../chat/tabs/tabAccess';
import { describeRefusal } from './updateText';

/** Live update status from the main process, plus the two user actions. Inert outside Electron. */
export function useUpdateStatus() {
  const bridge = window.escodeDesktop?.updates;
  const [status, setStatus] = useState<UpdateStatus | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const isStreaming = useChatStore(anyTabStreaming);

  useEffect(() => {
    if (!bridge) return undefined;
    let alive = true;
    void bridge.getStatus().then((s) => alive && setStatus(s));
    const off = bridge.onStatus((s) => {
      setStatus(s);
      setNotice(null);
    });
    return () => {
      alive = false;
      off();
    };
  }, [bridge]);

  const download = useCallback(async () => {
    if (!bridge) return;
    const result = await bridge.download();
    if (!result.ok) setNotice(describeRefusal(result.reason));
  }, [bridge]);

  const install = useCallback(async () => {
    if (!bridge) return;
    const result = await bridge.install(isStreaming);
    if (!result.ok) setNotice(describeRefusal(result.reason));
  }, [bridge, isStreaming]);

  return {
    available: Boolean(bridge),
    status,
    notice,
    isStreaming,
    download,
    install,
    dismissNotice: () => setNotice(null)
  };
}

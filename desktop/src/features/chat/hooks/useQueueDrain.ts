import { useEffect } from 'react';
import { useChatStore } from '../store';

/** Sends the next queued prompt automatically as soon as the agent finishes the current turn. */
export function useQueueDrain(): void {
  const isStreaming = useChatStore((s) => s.isStreaming);
  const queuedCount = useChatStore((s) => s.queuedPrompts.length);
  useEffect(() => {
    if (!isStreaming && queuedCount > 0) useChatStore.getState().drainQueue();
  }, [isStreaming, queuedCount]);
}

import { useEffect } from 'react';
import { useBackgroundJobsStore } from './backgroundJobsStore';

/** Reloads the background jobs while the component using it is shown (live status and log). */
export function useBackgroundJobPolling(intervalMs = 2000): void {
  useEffect(() => {
    const refresh = useBackgroundJobsStore.getState().refresh;
    void refresh();
    const timer = setInterval(() => void refresh(), intervalMs);
    return () => clearInterval(timer);
  }, [intervalMs]);
}

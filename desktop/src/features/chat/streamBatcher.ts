import type { AgentStreamEvent } from '../../types/api';

type Schedule = (flush: () => void) => void;

/**
 * Frame-batches `reasoning` / `delta` text so the UI re-renders at most once per animation frame instead of
 * once per token. Other events should call `flush()` first when ordering against text matters.
 */
export function createStreamTextBatcher(
  apply: (evt: AgentStreamEvent) => void,
  schedule: Schedule = (flush) => requestAnimationFrame(flush)
) {
  let reasoning = '';
  let delta = '';
  let scheduled = false;

  const flush = () => {
    scheduled = false;
    if (reasoning) {
      const text = reasoning;
      reasoning = '';
      apply({ type: 'reasoning', text });
    }
    if (delta) {
      const text = delta;
      delta = '';
      apply({ type: 'delta', text });
    }
  };

  const push = (evt: AgentStreamEvent) => {
    if (evt.type === 'reasoning') reasoning += evt.text ?? '';
    else delta += evt.text ?? '';
    if (!scheduled) {
      scheduled = true;
      schedule(flush);
    }
  };

  return { push, flush };
}

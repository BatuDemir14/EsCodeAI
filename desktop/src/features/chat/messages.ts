import type { ChatMessage } from '../../types/api';

/** Path of the plan file saved by a successful `save_plan` tool call in this message, if any. */
export function approvedPlanPathOf(msg: ChatMessage): string | undefined {
  const planRecord = msg.toolCalls?.find((tool) => tool.toolName === 'save_plan' && tool.success);
  if (!planRecord) return undefined;
  try {
    return JSON.parse(planRecord.argumentsJson).path;
  } catch {
    return undefined;
  }
}

/** Most recent user message, used by "re-run". */
export function lastUserMessage(messages: ChatMessage[]): ChatMessage | undefined {
  return [...messages].reverse().find((x) => x.role === 'user');
}

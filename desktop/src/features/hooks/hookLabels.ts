import type { HookDto, HookEvent, HookOutcome, HookRunInfo, HookSource } from '../../types/hooks';

export const HOOK_EVENT_LABELS: Record<HookEvent, string> = {
  PreToolUse: 'Araç öncesi',
  PostToolUse: 'Araç sonrası',
  UserPromptSubmit: 'Mesaj gönderilince',
  Stop: 'Tur bitince'
};

export const HOOK_OUTCOME_LABELS: Record<HookOutcome, string> = {
  ok: 'tamam',
  blocked: 'engelledi',
  warning: 'uyarı',
  timeout: 'zaman aşımı',
  error: 'hata'
};

export const HOOK_SOURCE_LABELS: Record<HookSource, string> = {
  user: 'kullanıcı',
  workspace: 'workspace'
};

/** Duration as the chat shows it: "850 ms" below a second, "1,2 sn" above. */
export function formatHookDuration(ms: number): string {
  if (ms < 1000) return `${Math.max(0, Math.round(ms))} ms`;
  return `${(ms / 1000).toFixed(1).replace('.', ',')} sn`;
}

/** The single chat line of a hook run: "Hook · Araç öncesi · write_file · node guard.js — engelledi (120 ms)". */
export function hookRunSummary(run: HookRunInfo): string {
  const parts = ['Hook', HOOK_EVENT_LABELS[run.event] ?? run.event];
  if (run.toolName) parts.push(run.toolName);
  parts.push(run.name);
  return `${parts.join(' · ')} — ${HOOK_OUTCOME_LABELS[run.outcome] ?? run.outcome} (${formatHookDuration(run.durationMs)})`;
}

/** The full command line of a definition, arguments quoted when they contain spaces. */
export function hookCommandLine(hook: Pick<HookDto, 'command' | 'args'>): string {
  if (!hook.args || hook.args.length === 0) return hook.command;
  return [hook.command, ...hook.args.map((a) => (/\s/.test(a) || a === '' ? JSON.stringify(a) : a))].join(' ');
}

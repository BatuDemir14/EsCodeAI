import type { AgentSkill } from '../../../types/api';
import type { SlashCommandDto } from '../../../types/slashCommands';

/** App commands handled in the desktop app; they never reach the model. */
export type ActionCommandName = 'clear' | 'compact' | 'model' | 'mode' | 'index' | 'help';

/**
 * One entry of the composer's slash menu.
 * - `action`: runs an existing app action (new chat, compaction, ...) instead of sending a message.
 * - `prompt`: sent as typed; the backend expands it (built-in /review, /init and custom command files).
 * - `skill`: an enabled skill; `/name` in the message activates it.
 */
export interface ComposerCommand {
  name: string;
  description: string;
  kind: 'action' | 'prompt' | 'skill';
  /** Shown next to the name, e.g. "proje" for workspace commands. */
  sourceLabel: string;
  acceptsArguments: boolean;
  /** Placeholder for the arguments, e.g. `<mod>`. */
  argumentHint?: string;
}

export const ACTION_COMMANDS: (ComposerCommand & { name: ActionCommandName })[] = [
  {
    name: 'clear',
    description: 'Yeni sohbet başlat',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: false
  },
  {
    name: 'compact',
    description: 'Önceki mesajları şimdi özetle',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: false
  },
  {
    name: 'model',
    description: 'Modeli değiştir',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: true,
    argumentHint: '<model>'
  },
  {
    name: 'mode',
    description: 'Çalışma modunu değiştir',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: true,
    argumentHint: '<mod>'
  },
  {
    name: 'index',
    description: 'Kod indeksini oluştur / güncelle',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: false
  },
  {
    name: 'help',
    description: 'Tüm komutları listele',
    kind: 'action',
    sourceLabel: 'yerleşik',
    acceptsArguments: false
  }
];

const SOURCE_LABELS: Record<SlashCommandDto['source'], string> = {
  builtin: 'yerleşik',
  workspace: 'proje',
  user: 'kullanıcı'
};

/** Built-in actions, then the backend's prompt commands, then skills; a later entry never shadows an earlier name. */
export function buildCommandList(promptCommands: SlashCommandDto[], skills: AgentSkill[]): ComposerCommand[] {
  const list: ComposerCommand[] = [...ACTION_COMMANDS];
  const taken = new Set(list.map((c) => c.name));
  for (const c of promptCommands) {
    if (taken.has(c.name)) continue;
    taken.add(c.name);
    list.push({
      name: c.name,
      description: c.description,
      kind: 'prompt',
      sourceLabel: c.shadowedBy
        ? `${SOURCE_LABELS[c.source] ?? c.source} · aynı adlı kullanıcı komutu öncelikli`
        : (SOURCE_LABELS[c.source] ?? c.source),
      acceptsArguments: c.acceptsArguments,
      argumentHint: c.acceptsArguments ? '<metin>' : undefined
    });
  }
  for (const s of skills) {
    const name = s.slashCommand?.toLowerCase();
    if (!s.isEnabled || !name || taken.has(name)) continue;
    taken.add(name);
    list.push({ name, description: s.name, kind: 'skill', sourceLabel: 'skill', acceptsArguments: true });
  }
  return list;
}

/**
 * The text typed after `/` while the user is still typing a command name: the composer starts with `/` and no
 * whitespace follows yet. Null means the menu is closed.
 */
export function slashQuery(prompt: string): string | null {
  if (!prompt.startsWith('/')) return null;
  const rest = prompt.slice(1);
  return /\s/.test(rest) ? null : rest.toLowerCase();
}

/** Commands whose name starts with the query first, then those whose name or description contains it. */
export function filterCommands(commands: ComposerCommand[], query: string): ComposerCommand[] {
  const q = query.trim().toLowerCase();
  if (!q) return commands;
  const prefix = commands.filter((c) => c.name.startsWith(q));
  const rest = commands.filter(
    (c) => !c.name.startsWith(q) && (c.name.includes(q) || c.description.toLowerCase().includes(q))
  );
  return [...prefix, ...rest];
}

/** Splits `/name arguments`; null for text that does not start with a command name. */
export function parseSlashInput(text: string): { name: string; args: string } | null {
  const match = /^\/((?:workspace:)?[A-Za-z0-9][A-Za-z0-9_-]{0,39})(?:\s+([\s\S]*))?$/.exec(text.trim());
  if (!match) return null;
  return { name: match[1].toLowerCase(), args: (match[2] ?? '').trim() };
}

/** The action command a message invokes, if any (prompt commands and unknown `/words` are sent as text). */
export function findActionCommand(text: string): { name: ActionCommandName; args: string } | null {
  const parsed = parseSlashInput(text);
  if (!parsed) return null;
  const action = ACTION_COMMANDS.find((c) => c.name === parsed.name);
  return action ? { name: action.name, args: parsed.args } : null;
}

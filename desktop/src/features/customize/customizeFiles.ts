/**
 * The project customisation files EsCode loads (the same locations the backend loaders and the agent's
 * save_* tools use), and their text formats.
 */
export const SKILLS_DIR = '.escode/skills';
export const COMMANDS_DIR = '.escode/commands';
export const RULES_DIR = '.escode/rules';
export const HOOKS_FILE = '.escode/hooks.json';

/** Names the app reserves for its own slash commands. */
export const RESERVED_NAMES = new Set(['clear', 'compact', 'model', 'mode', 'index', 'help', 'review', 'init']);

const NAME_PATTERN = /^[a-z0-9][a-z0-9_-]{0,39}$/;

/** Lower-case, trimmed, without a leading '/'. */
export function normalizeName(name: string): string {
  return name.trim().replace(/^\/+/, '').toLowerCase();
}

/** Why a skill/command/rule name cannot be used, or null when it is fine. */
export function nameProblem(name: string, kind: 'skill' | 'command' | 'rule'): string | null {
  const n = normalizeName(name);
  if (!n) return 'Ad gerekli.';
  if (!NAME_PATTERN.test(n)) return "Ad yalnızca küçük harf, rakam, '-' ve '_' içerebilir (en fazla 40 karakter).";
  if (kind !== 'rule' && RESERVED_NAMES.has(n)) return `/${n} uygulamanın yerleşik komutu; başka bir ad seçin.`;
  return null;
}

export const skillFilePath = (name: string) => `${SKILLS_DIR}/${normalizeName(name)}/SKILL.md`;
export const skillFolderPath = (name: string) => `${SKILLS_DIR}/${normalizeName(name)}`;
export const commandFilePath = (name: string) => `${COMMANDS_DIR}/${normalizeName(name)}.md`;
export const ruleFilePath = (name: string) => `${RULES_DIR}/${normalizeName(name)}.md`;

/** One line, as front matter needs it. */
function oneLine(value: string): string {
  return value.replace(/[\r\n]+/g, ' ').trim();
}

/**
 * A SKILL.md: front matter (display name, the slash command when it differs from the name, description), then the
 * Markdown instructions. New files go in a folder named after the command.
 */
export function composeSkillFile(
  command: string,
  name: string,
  description: string,
  instructions: string,
  /** Folder the file is in; when it is not the command, the command line is always written. */
  folder?: string
): string {
  const slash = normalizeName(command);
  const display = oneLine(name) || slash;
  const needsCommand = display !== slash || (folder !== undefined && folder !== slash);
  const commandLine = needsCommand ? `command: ${slash}\n` : '';
  return `---\nname: ${display}\n${commandLine}description: ${oneLine(description)}\n---\n\n${instructions.replace(/\r\n/g, '\n').trim()}\n`;
}

/** How a skill is shown: `/command · Name`, or just `/command` when the name adds nothing. */
export function skillLabel(skill: { slashCommand: string; name?: string | null }): string {
  const name = skill.name?.trim();
  return name && name.toLowerCase() !== skill.slashCommand.toLowerCase()
    ? `/${skill.slashCommand} · ${name}`
    : `/${skill.slashCommand}`;
}

/** A command file: front matter (description, optional mode), then the prompt (`$ARGUMENTS` = text after the name). */
export function composeCommandFile(description: string, prompt: string, mode?: string): string {
  const modeLine = mode?.trim() ? `mode: ${mode.trim()}\n` : '';
  return `---\ndescription: ${oneLine(description)}\n${modeLine}---\n\n${prompt.replace(/\r\n/g, '\n').trim()}\n`;
}

/** The address the editor opens for a path of the first root (`root:path` when several roots are open). */
export function firstRootAddress(roots: readonly { name: string }[], relativePath: string): string {
  return roots.length > 1 ? `${roots[0].name}:${relativePath}` : relativePath;
}

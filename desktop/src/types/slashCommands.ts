/** A prompt slash command from `GET /api/commands` (its text stays on the backend). */
export interface SlashCommandDto {
  name: string;
  description: string;
  /** `builtin`, `workspace` (.escode/commands) or `user` (application data `commands/`). */
  source: 'builtin' | 'workspace' | 'user';
  mode?: string | null;
  model?: string | null;
  acceptsArguments: boolean;
  /**
   * Set on a workspace command whose name a user command already has (`user`): it is listed with the
   * qualified `name` `workspace:<name>` and the plain name runs the user's command.
   */
  shadowedBy?: string | null;
}

/** A command file the backend skipped, and why. */
export interface SlashCommandProblem {
  source: string;
  file: string;
  message: string;
}

export interface SlashCommandList {
  commands: SlashCommandDto[];
  problems: SlashCommandProblem[];
}

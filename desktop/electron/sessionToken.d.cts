export const TOKEN_ENV: string;
export const MIN_TOKEN_LENGTH: number;
export function resolveSessionToken(env: Record<string, string | undefined>): string;
export function backendEnv(env: Record<string, string | undefined>, token: string): Record<string, string | undefined>;
export function isTrustedRendererUrl(
  rawUrl: string,
  options: { distIndexPath: string; devServerOrigins: string[]; isPackaged: boolean; platform?: string }
): boolean;
export function isLoopbackHttpUrl(rawUrl: string): boolean;

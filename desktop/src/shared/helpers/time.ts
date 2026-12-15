/** Compact relative timestamp such as `just now`, `5m ago`, `3h ago`, `2d ago`. */
export function formatRelativeTime(isoUtc: string): string {
  if (!isoUtc) return 'just now';
  const diffSec = Math.max(0, Math.floor((Date.now() - new Date(isoUtc).getTime()) / 1000));
  if (diffSec < 45) return 'just now';
  if (diffSec < 3600) return `${Math.floor(diffSec / 60)}m ago`;
  if (diffSec < 86400) return `${Math.floor(diffSec / 3600)}h ago`;
  return `${Math.floor(diffSec / 86400)}d ago`;
}

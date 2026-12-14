/** Lower-cased exact host the user typed (scheme, path, port and `*.` removed); null when unusable. */
export function normalizeDomainInput(input: string): string | null {
  const d = input
    .trim()
    .toLowerCase()
    .replace(/^[a-z]+:\/\//, '')
    .split('/')[0]
    .replace(/^\*\./, '')
    .replace(/:\d+$/, '')
    .replace(/\.$/, '');
  return /^[\p{L}\p{N}-]+(\.[\p{L}\p{N}-]+)+$/u.test(d) ? d : null;
}

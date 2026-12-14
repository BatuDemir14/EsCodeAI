import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const { publisherNamesFromUpdateConfig, readPublisherNames, isAuthenticodeValid } = createRequire(import.meta.url)(
  './winSignature.cjs'
);

describe('Windows update signature gate', () => {
  it('reads publisherName from app-update.yml (list or scalar)', () => {
    const list =
      'owner: emresoyleriz\nrepo: EsCodeAI\nprovider: github\npublisherName:\n  - Example Ltd\n  - "Other Co"\n';
    expect(publisherNamesFromUpdateConfig(list)).toEqual(['Example Ltd', 'Other Co']);
    expect(publisherNamesFromUpdateConfig("publisherName: 'Example Ltd'\n")).toEqual(['Example Ltd']);
  });

  it('finds no publisher in an unsigned build’s config or without a config', () => {
    expect(publisherNamesFromUpdateConfig('owner: emresoyleriz\nrepo: EsCodeAI\nprovider: github\n')).toEqual([]);
    expect(
      readPublisherNames('C:\\\\missing', {
        readFile: () => {
          throw new Error('ENOENT');
        }
      })
    ).toEqual([]);
  });

  it('accepts only a Valid Authenticode status and passes the path through the environment', async () => {
    const seen = [];
    const fake =
      (status, err = null) =>
      (cmd, args, opts, cb) => {
        seen.push({ cmd, args, file: opts.env.ESCODE_SIGNED_FILE });
        cb(err, `${status}\r\n`);
      };
    expect(await isAuthenticodeValid('C:\\App\\EsCode.exe', { run: fake('Valid') })).toBe(true);
    expect(await isAuthenticodeValid('C:\\App\\EsCode.exe', { run: fake('NotSigned') })).toBe(false);
    expect(await isAuthenticodeValid('C:\\App\\EsCode.exe', { run: fake('', new Error('x')) })).toBe(false);
    expect(seen[0].file).toBe('C:\\App\\EsCode.exe');
    expect(seen[0].args.join(' ')).not.toContain('EsCode.exe');
  });
});

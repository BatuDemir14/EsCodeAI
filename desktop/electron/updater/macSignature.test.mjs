import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const { appBundleOf, isDeveloperIdSignature, isDeveloperIdSigned } = createRequire(import.meta.url)(
  './macSignature.cjs'
);

const SIGNED = [
  'Executable=/Applications/EsCode AI IDE.app/Contents/MacOS/EsCode AI IDE',
  'Authority=Developer ID Application: Example Ltd (ABCDE12345)',
  'Authority=Developer ID Certification Authority',
  'Authority=Apple Root CA',
  'TeamIdentifier=ABCDE12345'
].join('\n');
const ADHOC = ['Executable=/x', 'Signature=adhoc', 'TeamIdentifier=not set'].join('\n');

describe('macOS signature check for updates', () => {
  it('finds the app bundle of the executable', () => {
    expect(appBundleOf('/Applications/EsCode AI IDE.app/Contents/MacOS/EsCode AI IDE')).toBe(
      '/Applications/EsCode AI IDE.app'
    );
    expect(appBundleOf('/usr/local/bin/electron')).toBeNull();
  });

  it('accepts only a Developer ID signature', () => {
    expect(isDeveloperIdSignature(SIGNED)).toBe(true);
    expect(isDeveloperIdSignature(ADHOC)).toBe(false);
    expect(isDeveloperIdSignature('')).toBe(false);
  });

  it('runs codesign on the bundle and treats a failure as unsigned', async () => {
    const calls = [];
    const ok = await isDeveloperIdSigned('/Applications/E.app/Contents/MacOS/E', {
      run: (cmd, args, _opts, cb) => {
        calls.push([cmd, ...args]);
        cb(null, '', SIGNED);
      }
    });
    expect(ok).toBe(true);
    expect(calls).toEqual([['/usr/bin/codesign', '-dv', '--verbose=2', '/Applications/E.app']]);

    const failed = await isDeveloperIdSigned('/Applications/E.app/Contents/MacOS/E', {
      run: (_c, _a, _o, cb) => cb(new Error('code object is not signed at all'), '', '')
    });
    expect(failed).toBe(false);
  });
});

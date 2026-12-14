import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const { UPDATE_SOURCE, updateCheckBlockReason, assertTrustedFeed, countActiveJobs, installBlockReason } = createRequire(
  import.meta.url
)('./updatePolicy.cjs');

const packagedMac = { isPackaged: true, env: {}, enabled: true, platform: 'darwin', macSigned: true };

describe('updateCheckBlockReason', () => {
  it('never checks in development (not packaged)', () => {
    expect(updateCheckBlockReason({ ...packagedMac, isPackaged: false })).toBe('development');
  });

  it('never checks under a test runner or with the environment switch', () => {
    expect(updateCheckBlockReason({ ...packagedMac, env: { VITEST: 'true' } })).toBe('test');
    expect(updateCheckBlockReason({ ...packagedMac, env: { NODE_ENV: 'test' } })).toBe('test');
    expect(updateCheckBlockReason({ ...packagedMac, env: { ESCODE_DISABLE_UPDATES: '1' } })).toBe('test');
  });

  it('respects the setting', () => {
    expect(updateCheckBlockReason({ ...packagedMac, enabled: false })).toBe('disabled-in-settings');
  });

  it('macOS: only a Developer ID signed app updates', () => {
    expect(updateCheckBlockReason({ ...packagedMac, macSigned: false })).toBe('unsigned-mac');
    expect(updateCheckBlockReason(packagedMac)).toBeNull();
  });

  it('Windows: needs a configured publisher name AND a validly signed running app', () => {
    const win = { isPackaged: true, env: {}, enabled: true, platform: 'win32' };
    expect(updateCheckBlockReason(win)).toBe('unsigned-win');
    expect(updateCheckBlockReason({ ...win, winPublisherConfigured: true, winSigned: false })).toBe('unsigned-win');
    expect(updateCheckBlockReason({ ...win, winPublisherConfigured: false, winSigned: true })).toBe('unsigned-win');
    expect(updateCheckBlockReason({ ...win, winPublisherConfigured: true, winSigned: true })).toBeNull();
  });

  it('Linux: never self-updates (no signature check for AppImage / deb)', () => {
    const linux = { isPackaged: true, env: {}, enabled: true, platform: 'linux' };
    expect(updateCheckBlockReason(linux)).toBe('linux-manual');
    expect(updateCheckBlockReason({ ...linux, isAppImage: true, macSigned: true, winSigned: true })).toBe(
      'linux-manual'
    );
  });
});

describe('assertTrustedFeed', () => {
  it('accepts only this repository’s GitHub Releases', () => {
    expect(assertTrustedFeed({ ...UPDATE_SOURCE })).toEqual(UPDATE_SOURCE);
    expect(UPDATE_SOURCE).toEqual({ provider: 'github', owner: 'emresoyleriz', repo: 'EsCodeAI' });
    expect(Object.isFrozen(UPDATE_SOURCE)).toBe(true);
  });

  it.each([
    [{ provider: 'generic', url: 'http://updates.example.com/' }],
    [{ provider: 'generic', url: 'https://updates.example.com/' }],
    [{ provider: 'github', owner: 'someone-else', repo: 'EsCodeAI' }],
    [{ provider: 'github', owner: 'emresoyleriz', repo: 'Other' }],
    [{ ...UPDATE_SOURCE, host: 'github.example.com' }],
    [{ ...UPDATE_SOURCE, protocol: 'http' }],
    [{ ...UPDATE_SOURCE, private: true }],
    [{ provider: 's3', bucket: 'x' }],
    [null],
    ['https://github.com/emresoyleriz/EsCodeAI']
  ])('refuses %j', (feed) => {
    expect(() => assertTrustedFeed(feed)).toThrow(/Refusing/);
  });
});

describe('install gating', () => {
  it('counts unfinished agent jobs (numeric or named status)', () => {
    const jobs = [
      { status: 0 },
      { status: 1 },
      { status: 2 },
      { status: 3 },
      { status: 4 },
      { status: 5 },
      { status: 6 }
    ];
    expect(countActiveJobs(jobs)).toBe(4);
    expect(countActiveJobs([{ status: 'Running' }, { status: 'Completed' }])).toBe(1);
    expect(countActiveJobs(undefined)).toBe(0);
  });

  it('blocks installing while anything runs', () => {
    expect(installBlockReason({ ready: false, rendererBusy: false, activeJobs: 0 })).toBe('not-ready');
    expect(installBlockReason({ ready: true, rendererBusy: true, activeJobs: 0 })).toBe('agent-turn-running');
    expect(installBlockReason({ ready: true, rendererBusy: false, activeJobs: 2 })).toBe('background-jobs-running');
    expect(installBlockReason({ ready: true, rendererBusy: false, activeJobs: null })).toBe('jobs-unknown');
    expect(installBlockReason({ ready: true, rendererBusy: false, activeJobs: 0 })).toBeNull();
  });
});

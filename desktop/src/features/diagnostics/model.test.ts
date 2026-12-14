import { describe, expect, it } from 'vitest';
import { makeDiagnostic, makeServerStatus } from '../../test/factories';
import {
  applySnapshot,
  countAll,
  filesOfRoot,
  matchRootPath,
  reduceStreamEvent,
  retainRoots,
  type DiagnosticsData
} from './model';

const empty: DiagnosticsData = { files: {}, servers: {} };
const open = ['/ws/api', '/ws/web'];

describe('diagnostics model', () => {
  it('stores the diagnostics of a file of an open root, under the root path the app uses', () => {
    const d = makeDiagnostic();
    const next = reduceStreamEvent(
      empty,
      { type: 'diagnostics', workspacePath: '/WS/api/', path: 'src\\a.ts', diagnostics: [d] },
      open
    );

    expect(next.files).toEqual({ '/ws/api': { 'src/a.ts': [d] } });
  });

  it('clears a file with an empty list and leaves the other files alone', () => {
    const data: DiagnosticsData = {
      files: { '/ws/api': { 'src/a.ts': [makeDiagnostic()], 'src/b.ts': [makeDiagnostic({ line: 9 })] } },
      servers: {}
    };

    const next = reduceStreamEvent(
      data,
      { type: 'diagnostics', workspacePath: '/ws/api', path: 'src/a.ts', diagnostics: [] },
      open
    );

    expect(Object.keys(next.files['/ws/api'])).toEqual(['src/b.ts']);
  });

  it('ignores events of a folder that is not open, and a clear of an unknown file', () => {
    const evt = { type: 'diagnostics' as const, workspacePath: '/elsewhere', path: 'a.ts', diagnostics: [] };
    expect(reduceStreamEvent(empty, evt, open)).toBe(empty);
    expect(reduceStreamEvent(empty, { ...evt, workspacePath: '/ws/api' }, open)).toBe(empty);
  });

  it('replaces the server statuses of a root on a status event', () => {
    const servers = [makeServerStatus({ state: 'approval_required' })];
    const next = reduceStreamEvent(empty, { type: 'status', workspacePath: '/ws/web', servers }, open);
    expect(next.servers).toEqual({ '/ws/web': servers });
  });

  it('matches root paths ignoring case and trailing separators', () => {
    expect(matchRootPath(open, 'C:\\x')).toBeUndefined();
    expect(matchRootPath(['C:\\Repo\\api'], 'c:\\repo\\api\\')).toBe('C:\\Repo\\api');
  });

  it('applies a whole-root snapshot or the snapshot of one file', () => {
    const d = makeDiagnostic();
    const data: DiagnosticsData = { files: { '/ws/api': { 'old.ts': [d], 'src/a.ts': [d] } }, servers: {} };

    const whole = applySnapshot(data, '/ws/api', {
      workspacePath: '/ws/api',
      files: [{ path: 'new.ts', diagnostics: [d] }]
    });
    expect(Object.keys(whole.files['/ws/api'])).toEqual(['new.ts']);

    const one = applySnapshot(data, '/ws/api', { workspacePath: '/ws/api', files: [] }, 'src/a.ts');
    expect(Object.keys(one.files['/ws/api'])).toEqual(['old.ts']);
  });

  it('counts errors and warnings of the given roots and forgets closed roots', () => {
    const data: DiagnosticsData = {
      files: {
        '/ws/api': { 'a.ts': [makeDiagnostic(), makeDiagnostic({ severity: 'warning' })] },
        '/ws/web': { 'b.ts': [makeDiagnostic(), makeDiagnostic({ severity: 'hint' })] }
      },
      servers: { '/ws/web': [makeServerStatus()] }
    };

    expect(countAll(data.files)).toEqual({ errors: 2, warnings: 1 });
    expect(countAll(data.files, ['/ws/web'])).toEqual({ errors: 1, warnings: 0 });
    expect(retainRoots(data, ['/ws/api'])).toEqual({ files: { '/ws/api': data.files['/ws/api'] }, servers: {} });
  });

  it('lists files by path with the most severe problems first', () => {
    const files = filesOfRoot({
      'z.ts': [makeDiagnostic()],
      'a.ts': [makeDiagnostic({ severity: 'warning', line: 1 }), makeDiagnostic({ line: 5 })]
    });
    expect(files.map((f) => f.rel)).toEqual(['a.ts', 'z.ts']);
    expect(files[0].diagnostics.map((d) => d.severity)).toEqual(['error', 'warning']);
  });
});

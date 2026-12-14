import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const { descendantsOf, taskkillArgs, windowsSessionPids } = require('./processTree.cjs');

describe('descendantsOf', () => {
  it('walks the parent-pid table from the root, with CRLF output and noise lines', () => {
    const listing = '10 1\r\n11 10\r\n12 11\r\n13 99\r\n\r\n14 12\r\nnot a line\r\n15 15\r\n';
    expect(descendantsOf(10, listing).sort((a, b) => a - b)).toEqual([10, 11, 12, 14]);
  });

  it('never lists the calling process', () => {
    expect(descendantsOf(10, `${process.pid} 10\n`)).toEqual([10]);
  });
});

describe('taskkillArgs', () => {
  it('ends several trees with one forced taskkill', () => {
    expect(taskkillArgs([7, 8])).toEqual(['/PID', '7', '/PID', '8', '/T', '/F']);
  });
});

describe('windowsSessionPids', () => {
  it('falls back to the shell alone when the process table cannot be read', () => {
    const run = () => {
      throw new Error('no powershell');
    };
    expect(windowsSessionPids(42, { run })).toEqual([42]);
  });

  it('reads the process table through PowerShell CIM', () => {
    let call;
    const run = (file, args) => {
      call = { file, args };
      return '42 1\r\n43 42\r\n';
    };
    expect(windowsSessionPids(42, { run })).toEqual([42, 43]);
    expect(call.file).toBe('powershell.exe');
    expect(call.args.join(' ')).toContain('Win32_Process');
  });
});

import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const { resolveBackendCommand } = createRequire(import.meta.url)('./backendLauncher.cjs');

const URL = 'http://127.0.0.1:5188';
const existing =
  (...paths) =>
  (candidate) =>
    paths.includes(candidate);

describe('resolveBackendCommand', () => {
  it('runs the built EsCode.Api.exe on Windows', () => {
    const exe = 'C:\\repo\\backend\\EsCode.Api\\bin\\Debug\\net10.0\\EsCode.Api.exe';
    const launch = resolveBackendCommand({
      backendRoot: 'C:\\repo\\backend\\EsCode.Api',
      backendUrl: URL,
      platform: 'win32',
      env: { PATH: '' },
      homeDir: 'C:\\Users\\dev',
      exists: existing(exe)
    });

    expect(launch).toEqual({ command: exe, args: ['--urls', URL], env: {} });
  });

  it('runs EsCode.Api.dll through dotnet on macOS when dotnet is on PATH', () => {
    const dll = '/repo/backend/EsCode.Api/bin/Debug/net10.0/EsCode.Api.dll';
    const launch = resolveBackendCommand({
      backendRoot: '/repo/backend/EsCode.Api',
      backendUrl: URL,
      platform: 'darwin',
      env: { PATH: '/usr/bin:/usr/local/bin' },
      homeDir: '/Users/dev',
      exists: existing(dll, '/usr/local/bin/dotnet')
    });

    expect(launch).toEqual({ command: 'dotnet', args: [dll, '--urls', URL], env: {} });
  });

  it('falls back to the user-local SDK in ~/.dotnet when dotnet is not on PATH', () => {
    const dll = '/repo/backend/EsCode.Api/bin/Debug/net10.0/EsCode.Api.dll';
    const launch = resolveBackendCommand({
      backendRoot: '/repo/backend/EsCode.Api',
      backendUrl: URL,
      platform: 'darwin',
      env: { PATH: '/usr/bin:/bin' },
      homeDir: '/Users/dev',
      exists: existing(dll, '/Users/dev/.dotnet/dotnet')
    });

    expect(launch).toEqual({
      command: '/Users/dev/.dotnet/dotnet',
      args: [dll, '--urls', URL],
      env: { DOTNET_ROOT: '/Users/dev/.dotnet' }
    });
  });

  it('never starts a Windows .exe on Linux, even if one is present', () => {
    const root = '/repo/backend/EsCode.Api';
    const launch = resolveBackendCommand({
      backendRoot: root,
      backendUrl: URL,
      platform: 'linux',
      env: { PATH: '/usr/bin' },
      homeDir: '/home/dev',
      exists: existing(`${root}/bin/Debug/net10.0/EsCode.Api.exe`, `${root}/EsCode.Api.csproj`, '/usr/bin/dotnet')
    });

    expect(launch).toEqual({
      command: 'dotnet',
      args: ['run', '--project', `${root}/EsCode.Api.csproj`, '--urls', URL],
      env: {}
    });
  });

  it('returns null when there is neither a build nor a project', () => {
    const launch = resolveBackendCommand({
      backendRoot: '/repo/backend/EsCode.Api',
      backendUrl: URL,
      platform: 'darwin',
      env: {},
      homeDir: '/Users/dev',
      exists: () => false
    });

    expect(launch).toBeNull();
  });
});

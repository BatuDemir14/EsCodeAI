import { createRequire } from 'node:module';
import net from 'node:net';
import { afterEach, describe, expect, it } from 'vitest';

const { pickBackendPort, isPortFree } = createRequire(import.meta.url)('./backendPort.cjs');

const blockers = [];

function occupy(port = 0) {
  return new Promise((resolve, reject) => {
    const server = net.createServer();
    server.once('error', reject);
    server.listen({ port, host: '127.0.0.1', exclusive: true }, () => {
      blockers.push(server);
      resolve(server.address().port);
    });
  });
}

afterEach(async () => {
  await Promise.all(blockers.splice(0).map((s) => new Promise((r) => s.close(r))));
});

describe('pickBackendPort', () => {
  it('keeps the preferred port when it is free', async () => {
    // A port the OS just released stands in for 5188, so the test never touches the real backend port.
    const probe = await occupy();
    await new Promise((r) => blockers.pop().close(r));

    expect(await pickBackendPort({ preferred: probe })).toBe(probe);
  });

  it('chooses another free port when the preferred one is taken', async () => {
    const taken = await occupy();

    const port = await pickBackendPort({ preferred: taken });

    expect(port).not.toBe(taken);
    expect(port).toBeGreaterThan(0);
    expect(await isPortFree(port)).toBe(true);
  });

  it('reports an occupied port as not free', async () => {
    const taken = await occupy();
    expect(await isPortFree(taken)).toBe(false);
  });
});

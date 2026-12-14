import { createRequire } from 'node:module';
import http from 'node:http';
import { afterEach, describe, expect, it } from 'vitest';

const { probeOwnedBackend, expectedProof } = createRequire(import.meta.url)('./backendProof.cjs');

const TOKEN = 'a'.repeat(64);
const servers = [];

/** A local HTTP server that records every request's headers; `answer` builds the health body. */
function serve(answer) {
  const seen = [];
  const server = http.createServer((req, res) => {
    seen.push({ url: req.url, headers: req.headers });
    const url = new URL(req.url, 'http://127.0.0.1');
    res.setHeader('Content-Type', 'application/json');
    res.end(JSON.stringify(answer(url.searchParams.get('challenge'), server.address().port)));
  });
  servers.push(server);
  return new Promise((resolve) =>
    server.listen(0, '127.0.0.1', () => resolve({ url: `http://127.0.0.1:${server.address().port}`, seen }))
  );
}

afterEach(async () => {
  await Promise.all(servers.splice(0).map((s) => new Promise((r) => s.close(r))));
});

describe('probeOwnedBackend', () => {
  it('never sends the token to a foreign server on the port, and does not trust it', async () => {
    const foreign = await serve(() => ({ status: 'ok', authorized: true, proof: 'f'.repeat(64) }));

    const state = await probeOwnedBackend(foreign.url, TOKEN);

    expect(state).toEqual({ up: true, owned: false });
    expect(foreign.seen).toHaveLength(1);
    expect(foreign.seen[0].headers.authorization).toBeUndefined();
    expect(JSON.stringify(foreign.seen)).not.toContain(TOKEN);
  });

  it('accepts a backend that proves it holds the token', async () => {
    const ours = await serve((challenge, port) => ({ status: 'ok', proof: expectedProof(TOKEN, challenge, port) }));

    expect(await probeOwnedBackend(ours.url, TOKEN)).toEqual({ up: true, owned: true });
    expect(ours.seen[0].headers.authorization).toBeUndefined();
    expect(ours.seen[0].url).toMatch(/challenge=[0-9a-f]{64}/);
  });

  it('rejects a relay that forwards the challenge to a real backend on another port', async () => {
    const relay = await serve((challenge, port) => ({ proof: expectedProof(TOKEN, challenge, port + 1) }));
    expect((await probeOwnedBackend(relay.url, TOKEN)).owned).toBe(false);
  });

  it('rejects a backend that holds a different token (an earlier attempt’s)', async () => {
    const stale = await serve((challenge, port) => ({ proof: expectedProof('b'.repeat(64), challenge, port) }));
    expect((await probeOwnedBackend(stale.url, TOKEN)).owned).toBe(false);
  });

  it('uses a fresh challenge every time', async () => {
    const ours = await serve((challenge, port) => ({ proof: expectedProof(TOKEN, challenge, port) }));
    await probeOwnedBackend(ours.url, TOKEN);
    await probeOwnedBackend(ours.url, TOKEN);
    expect(ours.seen[0].url).not.toBe(ours.seen[1].url);
  });

  it('reports nothing listening as down', async () => {
    const probe = await serve(() => ({}));
    await new Promise((r) => servers.pop().close(r));
    expect(await probeOwnedBackend(probe.url, TOKEN)).toEqual({ up: false, owned: false });
  });
});

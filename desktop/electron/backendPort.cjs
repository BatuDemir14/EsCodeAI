// Port selection for the backend a packaged app starts. Kept free of Electron imports so it can be unit tested.
const net = require('net');

const LOOPBACK = '127.0.0.1';
const PREFERRED_PORT = 5188;

/** Resolves to true when `port` can be bound on the loopback interface right now. */
function isPortFree(port, { host = LOOPBACK, createServer = net.createServer } = {}) {
  return new Promise((resolve) => {
    const server = createServer();
    server.unref();
    server.once('error', () => resolve(false));
    server.listen({ port, host, exclusive: true }, () => server.close(() => resolve(true)));
  });
}

/** Resolves to a port the operating system just handed out (bind to 0), released again before returning. */
function ephemeralPort({ host = LOOPBACK, createServer = net.createServer } = {}) {
  return new Promise((resolve, reject) => {
    const server = createServer();
    server.unref();
    server.once('error', reject);
    server.listen({ port: 0, host, exclusive: true }, () => {
      const address = server.address();
      const port = address && typeof address === 'object' ? address.port : 0;
      server.close(() => (port > 0 ? resolve(port) : reject(new Error('no port assigned'))));
    });
  });
}

/**
 * The port for the backend: the usual 5188 when it is free, otherwise any free loopback port. The backend binds it
 * a moment later, so another program can still take it in between; the caller retries with a new port then.
 */
async function pickBackendPort({ preferred = PREFERRED_PORT, host = LOOPBACK, createServer = net.createServer } = {}) {
  if (preferred && (await isPortFree(preferred, { host, createServer }))) return preferred;
  return ephemeralPort({ host, createServer });
}

module.exports = { LOOPBACK, PREFERRED_PORT, isPortFree, ephemeralPort, pickBackendPort };

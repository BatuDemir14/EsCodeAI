// Proves that the backend on a port holds our session token before the token is sent there (issue #19 security
// review). The health probe carries a fresh random challenge and NO Authorization header; the backend answers with
// HMAC-SHA256(SHA-256(token), "challenge:port") (backend: ApiSessionToken.ProofFor). A foreign process that took
// the port cannot compute it and never sees the token. Kept free of Electron imports so it can be unit tested.
const crypto = require('crypto');
const http = require('http');

function newChallenge() {
  return crypto.randomBytes(32).toString('hex');
}

function expectedProof(token, challenge, port) {
  const key = crypto.createHash('sha256').update(token, 'utf8').digest();
  return crypto.createHmac('sha256', key).update(`${challenge}:${port}`, 'utf8').digest('hex');
}

function proofMatches(token, challenge, port, proof) {
  if (typeof proof !== 'string' || !/^[0-9a-f]{64}$/.test(proof)) return false;
  return crypto.timingSafeEqual(Buffer.from(expectedProof(token, challenge, port), 'hex'), Buffer.from(proof, 'hex'));
}

/**
 * Resolves to { up, owned }: is anything answering /api/health at `baseUrl`, and is it a backend that holds
 * `token`? Never sends the token. Never rejects.
 */
function probeOwnedBackend(baseUrl, token, { get = http.get, timeoutMs = 1500, challenge = newChallenge() } = {}) {
  return new Promise((resolve) => {
    const down = { up: false, owned: false };
    let url;
    try {
      url = new URL(`${baseUrl}/api/health`);
    } catch {
      return resolve(down);
    }
    url.searchParams.set('challenge', challenge);
    const port = Number(url.port || 80);
    const req = get(url, { headers: {} }, (res) => {
      let body = '';
      res.setEncoding('utf8');
      res.on('data', (chunk) => {
        if (body.length < 64 * 1024) body += chunk;
      });
      res.on('end', () => {
        if (res.statusCode !== 200) return resolve({ up: true, owned: false });
        try {
          resolve({ up: true, owned: proofMatches(token, challenge, port, JSON.parse(body).proof) });
        } catch {
          resolve({ up: true, owned: false });
        }
      });
    });
    req.on('error', () => resolve(down));
    req.setTimeout(timeoutMs, () => {
      req.destroy();
      resolve(down);
    });
  });
}

module.exports = { newChallenge, expectedProof, proofMatches, probeOwnedBackend };

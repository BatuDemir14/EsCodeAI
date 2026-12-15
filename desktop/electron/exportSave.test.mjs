import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';

const { sanitizeBaseName, validateExportRequest, resolveExportTarget, registerExportIpc, CHANNEL } = createRequire(
  import.meta.url
)('./exportSave.cjs');

describe('session export saving', () => {
  let base;
  let appData;
  let out;

  beforeAll(() => {
    base = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'escode-export-')));
    appData = path.join(base, 'EsCode');
    out = path.join(base, 'out');
    fs.mkdirSync(appData);
    fs.mkdirSync(out);
  });
  afterAll(() => fs.rmSync(base, { recursive: true, force: true }));

  it('cleans the suggested file name', () => {
    expect(sanitizeBaseName('../../etc/passwd')).toBe('etc-passwd');
    expect(sanitizeBaseName('')).toBe('escode-oturum');
    expect(sanitizeBaseName('escode-oturum-ab12-20261214')).toBe('escode-oturum-ab12-20261214');
  });

  it('accepts only two strings under the size limit', () => {
    expect(validateExportRequest({ fileBaseName: 'a', json: '{}', markdown: '#' })).not.toBeNull();
    expect(validateExportRequest({ json: 1, markdown: '' })).toBeNull();
    expect(validateExportRequest(null)).toBeNull();
  });

  it('accepts .json and .md files outside the app data folder', () => {
    expect(resolveExportTarget(path.join(out, 'x.json'), [appData])).toEqual({
      target: path.join(out, 'x.json'),
      format: 'json'
    });
    expect(resolveExportTarget(path.join(out, 'x.MD'), [appData])?.format).toBe('markdown');
  });

  it('rejects other extensions, relative paths, the app data folder, missing folders and links', () => {
    expect(resolveExportTarget(path.join(out, 'x.db'), [appData])).toBeNull();
    expect(resolveExportTarget('x.json', [appData])).toBeNull();
    expect(resolveExportTarget(path.join(appData, 'escode_state.json'), [appData])).toBeNull();
    expect(resolveExportTarget(path.join(out, 'missing', 'x.json'), [appData])).toBeNull();
    const link = path.join(out, 'link.json');
    try {
      fs.symlinkSync(path.join(appData, 'target.json'), link);
    } catch {
      return; // Creating links needs extra rights on Windows; the other checks above still ran.
    }
    expect(resolveExportTarget(link, [appData])).toBeNull();
  });

  it('writes the format the user picked, and refuses untrusted pages', async () => {
    const handlers = {};
    const target = path.join(out, 'saved.md');
    registerExportIpc({
      ipcMain: { handle: (channel, fn) => (handlers[channel] = fn) },
      dialog: { showSaveDialog: vi.fn().mockResolvedValue({ canceled: false, filePath: target }) },
      getWindow: () => null,
      isTrustedSender: (event) => event.trusted,
      forbiddenDirs: () => [appData]
    });
    const request = { fileBaseName: 'x', json: '{"a":1}', markdown: '# Özet' };

    await expect(handlers[CHANNEL]({ trusted: false }, request)).rejects.toThrow();
    expect(await handlers[CHANNEL]({ trusted: true }, request)).toBe(target);
    expect(fs.readFileSync(target, 'utf8')).toBe('# Özet');
  });
});

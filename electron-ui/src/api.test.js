import { afterEach, describe, expect, it, vi } from 'vitest';
import { browseFolder, clearHistory, coverUrl, getSettings, startPreview, startSort, updateSettings } from './api';

function answer(status, text) {
  return vi.fn().mockResolvedValue({ ok: status < 400, status, text: () => Promise.resolve(text) });
}

describe('request errors', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('treats a proxy answering for a restarting container as the organizer not answering', async () => {
    vi.stubGlobal('fetch', answer(502, '<html><body>502 Bad Gateway</body></html>'));

    await expect(getSettings()).rejects.toMatchObject({ code: 'unreachable', status: 502 });
    await expect(getSettings()).rejects.not.toThrow(/HTTP/);
  });

  it('treats an answer that is not JSON as the organizer not answering', async () => {
    vi.stubGlobal('fetch', answer(404, '404 page not found'));

    await expect(getSettings()).rejects.toMatchObject({ code: 'unreachable' });
  });

  it('gives up on any request that takes too long, saves and starts included', async () => {
    // As fetch does when its AbortSignal.timeout fires.
    const fetch = vi.fn().mockRejectedValue(new DOMException('The operation timed out.', 'TimeoutError'));
    vi.stubGlobal('fetch', fetch);

    await expect(updateSettings({ copySpeed: 'gentle' })).rejects.toMatchObject({ code: 'timeout' });
    await expect(startSort()).rejects.toMatchObject({ code: 'timeout' });
    for (const [, options] of fetch.mock.calls) expect(options.signal).toBeInstanceOf(AbortSignal);
  });

  it("keeps the backend's own refusal, with its code and field", async () => {
    vi.stubGlobal(
      'fetch',
      answer(400, JSON.stringify({ error: 'No source folder is set.', code: 'notSet', field: 'sourcePath' }))
    );

    await expect(updateSettings({ sourcePath: '' })).rejects.toMatchObject({
      message: 'No source folder is set.',
      code: 'notSet',
      field: 'sourcePath',
    });
  });

  it('says to sign in when the server wants its password, not that it is gone', async () => {
    // What the server answers without a password is not JSON either.
    vi.stubGlobal('fetch', answer(401, ''));

    await expect(getSettings()).rejects.toMatchObject({
      code: 'signInNeeded',
      message: 'This organizer needs a password. Reload the page to sign in.',
    });
  });
});

describe('requests', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    delete window.electronAPI;
  });

  it('sends every change as JSON, a DELETE and an empty preview included', async () => {
    const fetch = vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve({}) });
    vi.stubGlobal('fetch', fetch);

    await startPreview();
    await clearHistory();

    expect(fetch.mock.calls.map(([path, { method }]) => `${method} ${path}`)).toEqual([
      'POST /api/sort/preview',
      'DELETE /api/history',
    ]);
    for (const [, options] of fetch.mock.calls) expect(options.headers['Content-Type']).toBe('application/json');
  });

  it('takes an answer without a body', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, status: 204, json: () => Promise.reject(new SyntaxError()) }));

    await expect(clearHistory()).resolves.toBeNull();
  });

  it('asks for a folder in a way no other web site can', async () => {
    const fetch = vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve({}) });
    vi.stubGlobal('fetch', fetch);

    await browseFolder({ path: '/mnt/Books & more', files: 'export' });
    await browseFolder();

    for (const [path, options] of fetch.mock.calls) {
      expect(`${options.method} ${path}`).toBe('POST /api/browse');
      expect(options.headers['Content-Type']).toBe('application/json');
    }
    expect(fetch.mock.calls.map(([, { body }]) => JSON.parse(body))).toEqual([
      { path: '/mnt/Books & more', files: 'export' },
      { path: '', files: 'none' },
    ]);
  });

  it("asks the desktop app's own backend for covers", () => {
    expect(coverUrl(3, 'a b')).toBe('/api/books/cover?index=3&v=a%20b');
    window.electronAPI = { backendUrl: 'http://127.0.0.1:49731' };
    expect(coverUrl(3, 'a')).toBe('http://127.0.0.1:49731/api/books/cover?index=3&v=a');
  });
});

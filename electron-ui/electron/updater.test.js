// @vitest-environment node
import { EventEmitter } from 'node:events';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);
const { createUpdater, installMethod, isReleaseUrl, isVersion } = require('./updater');

const RELEASES = 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases';

/** Resolves with `resolve`, whenever the test says so. */
function deferred() {
  const handle = {};
  handle.promise = new Promise((resolve, reject) => Object.assign(handle, { resolve, reject }));
  return handle;
}

describe('what the page may ask for', () => {
  it.each(['4.1.0', '10.20.30', '4.1.0-beta.1'])('accepts the version %s', (version) => {
    expect(isVersion(version)).toBe(true);
  });

  it.each([
    '',
    'latest',
    '4.1',
    'v4.1.0',
    '4.1.0/../../x',
    '4.1.0-',
    '4.1.0 ',
    '4.1.0\n',
    '04.1.0',
    null,
    4,
    ['4.1.0'],
  ])('refuses %j as a version', (version) => {
    expect(isVersion(version)).toBe(false);
  });

  it.each([RELEASES, `${RELEASES}/`, `${RELEASES}/tag/4.1.0`, `${RELEASES}/tag/4.1.0?a=b#notes`])('opens %s', (url) => {
    expect(isReleaseUrl(url)).toBe(true);
  });

  it.each([
    'https://github.com/orbitalteapot/OpenAudible-BookOrganizer',
    'https://github.com/orbitalteapot/OpenAudible-BookOrganizer-evil/releases',
    'https://github.com/someone/OpenAudible-BookOrganizer/releases/tag/4.1.0',
    `${RELEASES}/../../../someone/else/releases`,
    `${RELEASES}/%2e%2e/%2e%2e/%2e%2e/someone`,
    `${RELEASES}-elsewhere`,
    'http://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases',
    'https://github.com.evil.example/orbitalteapot/OpenAudible-BookOrganizer/releases',
    'https://user@github.com/orbitalteapot/OpenAudible-BookOrganizer/releases',
    'https://github.com:8443/orbitalteapot/OpenAudible-BookOrganizer/releases',
    'file:///etc/passwd',
    'javascript:alert(1)',
    '',
    undefined,
    { toString: () => RELEASES },
  ])('does not open %s', (url) => {
    expect(isReleaseUrl(url)).toBe(false);
  });
});

describe('how an update is installed', () => {
  let resourcesPath;
  const method = (options) =>
    installMethod({ packaged: true, platform: 'linux', resourcesPath, appImage: null, ...options });

  beforeEach(() => {
    resourcesPath = fs.mkdtempSync(path.join(os.tmpdir(), 'oabo-update-'));
  });
  afterEach(() => fs.rmSync(resourcesPath, { recursive: true, force: true }));

  it('by the installer on Windows, and by hand on macOS or when run from source', () => {
    expect(method({ platform: 'win32' })).toBe('installer');
    expect(method({ platform: 'darwin' })).toBeNull();
    expect(method({ platform: 'win32', packaged: false })).toBeNull();
  });

  it('by the package manager for a .deb or .rpm', () => {
    for (const type of ['deb', 'rpm\n']) {
      fs.writeFileSync(path.join(resourcesPath, 'package-type'), type);
      expect(method()).toBe('package');
    }
    fs.writeFileSync(path.join(resourcesPath, 'package-type'), 'pacman');
    expect(method()).toBeNull();
  });

  it('by replacing the file for an AppImage, and by hand for an unpacked copy', () => {
    expect(method({ appImage: '/apps/Book-Organizer.AppImage' })).toBe('appImage');
    expect(method()).toBeNull();

    // Left behind when both were packed from one folder.
    fs.writeFileSync(path.join(resourcesPath, 'package-type'), 'deb');
    expect(method({ appImage: '/apps/Book-Organizer.AppImage' })).toBe('appImage');
  });
});

describe('updating', () => {
  let folder;
  let file;
  let program;
  let autoUpdater;
  let sort;
  let hooks;
  let updater;

  const create = (options) => {
    updater = createUpdater({
      method: 'installer',
      program,
      load: () => autoUpdater,
      getSortState: async () => sort,
      ...hooks,
      ...options,
    });
  };
  const replaceProgram = () => {
    fs.writeFileSync(`${program}.new`, 'new version');
    fs.renameSync(`${program}.new`, program);
    return true;
  };
  const phase = () => updater.state().phase;
  const phases = () =>
    hooks.onState.mock.calls.map(([state]) => state.phase).filter((name, i, all) => name !== all[i - 1]);
  const settle = (ms = 0) => vi.advanceTimersByTimeAsync(ms);
  const offer = (version, change = {}) => ({
    isUpdateAvailable: true,
    updateInfo: { version, files: [{ url: `App-${version}.exe`, sha512: 'x' }] },
    cancellationToken: { cancel: vi.fn() },
    ...change,
  });
  const downloadedUpdate = async () => {
    updater.start('4.1.0', false);
    await settle();
    expect(phase()).toBe('ready');
  };

  beforeEach(() => {
    vi.useFakeTimers();
    for (const method of ['log', 'warn', 'error']) vi.spyOn(console, method).mockImplementation(() => {});
    folder = fs.mkdtempSync(path.join(os.tmpdir(), 'oabo-update-'));
    file = path.join(folder, 'App-4.1.0.exe');
    fs.writeFileSync(file, 'new version');
    program = path.join(folder, 'program');
    fs.writeFileSync(program, 'old version');

    sort = 'idle';
    autoUpdater = Object.assign(new EventEmitter(), {
      // As electron-updater sets them.
      autoDownload: true,
      autoInstallOnAppQuit: true,
      setFeedURL: vi.fn(),
      checkForUpdates: vi.fn(async () => offer('4.1.0')),
      downloadUpdate: vi.fn(async () => [file]),
      install: vi.fn(replaceProgram),
    });
    hooks = { quit: vi.fn(async () => true), relaunch: vi.fn(), onState: vi.fn() };
    create();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    fs.rmSync(folder, { recursive: true, force: true });
  });

  it('downloads the version asked for from its own release, and then waits to be told to install it', async () => {
    await downloadedUpdate();

    expect(autoUpdater.setFeedURL).toHaveBeenCalledWith(
      expect.objectContaining({ provider: 'generic', url: `${RELEASES}/download/4.1.0/` })
    );
    expect(phases()).toEqual(['starting', 'downloading', 'ready']);
    expect(updater.state()).toMatchObject({ version: '4.1.0', downloaded: true });
    await settle(60_000);
    expect(hooks.quit).not.toHaveBeenCalled();
  });

  it('never lets electron-updater download, install or go back a version by itself', async () => {
    await downloadedUpdate();

    expect(autoUpdater).toMatchObject({ autoDownload: false, autoInstallOnAppQuit: false, allowDowngrade: false });
    expect(autoUpdater.requestHeaders['x-user-staging-id']).toBe('none');
  });

  it('touches nothing until it is asked to', () => {
    const load = vi.fn();
    create({ load });

    expect(phase()).toBe('idle');
    updater.installDownloaded();
    updater.cancel();
    expect(load).not.toHaveBeenCalled();
    expect(hooks.onState).not.toHaveBeenCalled();
  });

  it.each([['4.1'], ['../4.1.0'], [undefined], [{ version: '4.1.0' }]])('ignores a request for %j', async (version) => {
    updater.start(version, false);
    await settle();
    expect(phase()).toBe('idle');
    expect(autoUpdater.checkForUpdates).not.toHaveBeenCalled();
  });

  it('does nothing where an update has to be installed by hand', async () => {
    create({ method: null });
    updater.start('4.1.0', true);
    await settle();
    expect(autoUpdater.checkForUpdates).not.toHaveBeenCalled();
  });

  it('says how far the download is', async () => {
    const download = deferred();
    autoUpdater.downloadUpdate.mockReturnValue(download.promise);
    updater.start('4.1.0', false);
    await settle();

    autoUpdater.emit('download-progress', { percent: 42, transferred: 42_000, total: 100_000 });
    expect(updater.state()).toMatchObject({ phase: 'downloading', percent: 42, transferred: 42_000, total: 100_000 });
    download.resolve([file]);
    await settle();
    expect(updater.state()).toMatchObject({ phase: 'ready', percent: null });
  });

  it('starts the Windows installer only once the app has quit', async () => {
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);

    expect(hooks.quit).toHaveBeenCalledTimes(1);
    expect(autoUpdater.install).not.toHaveBeenCalled();
    const [atQuit] = hooks.quit.mock.calls[0];
    atQuit();
    expect(autoUpdater.install).toHaveBeenCalledWith(false, true);
    expect(hooks.relaunch).not.toHaveBeenCalled();
  });

  it('can be asked again when quitting was called off', async () => {
    hooks.quit.mockResolvedValue(false);
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);
    expect(phase()).toBe('ready');

    updater.installDownloaded();
    await settle(1_000);
    expect(hooks.quit).toHaveBeenCalledTimes(2);
  });

  it.each(['appImage', 'package'])(
    'installs a new %s first, and has the app open again as it quits',
    async (method) => {
      const renamed = path.join(folder, 'App-4.1.0.AppImage');
      create({ method, appImage: method === 'appImage' ? path.join(folder, 'App-4.0.0.AppImage') : null });
      if (method === 'appImage')
        autoUpdater.install.mockImplementation(() => autoUpdater.emit('appimage-filename-updated', renamed));
      await downloadedUpdate();
      updater.installDownloaded();
      await settle(1_000);

      // The new copy is not started by electron-updater: it would find this one still running, and give way.
      expect(autoUpdater.install).toHaveBeenCalledWith(false, false);
      expect(phase()).toBe('installed');
      expect(hooks.quit).toHaveBeenCalledTimes(1);
      expect(hooks.relaunch).not.toHaveBeenCalled();
      const [atQuit] = hooks.quit.mock.calls[0];
      atQuit();
      expect(hooks.relaunch).toHaveBeenCalledWith(method === 'appImage' ? renamed : null);
    }
  );

  it('does not install it twice when quitting was called off after that', async () => {
    create({ method: 'package' });
    hooks.quit.mockResolvedValue(false);
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);
    updater.installDownloaded();
    updater.start('4.1.0', true);
    await settle(1_000);

    expect(phase()).toBe('installed');
    expect(autoUpdater.install).toHaveBeenCalledTimes(1);
  });

  it('keeps the app open when the package was not installed, and can try again', async () => {
    create({ method: 'package' });
    // As electron-updater does when the password was refused, and it ignores every later try until told otherwise.
    autoUpdater.install.mockImplementationOnce(() => {
      autoUpdater.quitAndInstallCalled = true;
      autoUpdater.emit('error', new Error('Command pkexec exited with code 126'));
      return false;
    });
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);

    expect(updater.state()).toMatchObject({ phase: 'failed', downloaded: true });
    expect(updater.state().error).toMatch(/not installed/);
    expect(updater.state().error).not.toMatch(/pkexec/);
    expect(hooks.quit).not.toHaveBeenCalled();

    updater.installDownloaded();
    await settle(1_000);
    expect(autoUpdater.quitAndInstallCalled).toBe(false);
    expect(phase()).toBe('installed');
  });

  it('does not restart into the old version when nothing was installed after all', async () => {
    create({ method: 'package' });
    autoUpdater.install.mockReturnValue(true);
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);

    expect(updater.state().error).toMatch(/not installed/);
    expect(hooks.quit).not.toHaveBeenCalled();
  });

  it('leaves the AppImage alone when its folder cannot be written to', async () => {
    create({ method: 'appImage', appImage: '/nowhere/at/all/App.AppImage' });
    await downloadedUpdate();
    updater.installDownloaded();
    await settle(1_000);

    expect(updater.state().error).toMatch(/not allowed to change files in \/nowhere\/at\/all/);
    expect(autoUpdater.install).not.toHaveBeenCalled();
  });

  it('says so when the download has gone, and downloads it again when asked', async () => {
    await downloadedUpdate();
    fs.rmSync(file);
    updater.installDownloaded();
    await settle(1_000);

    expect(updater.state()).toMatchObject({ phase: 'failed', downloaded: false });
    expect(hooks.quit).not.toHaveBeenCalled();
  });

  describe('while a sort is running', () => {
    beforeEach(() => {
      sort = 'running';
    });

    it('waits for it to end before it downloads', async () => {
      updater.start('4.1.0', false);
      await settle(600_000);
      expect(phase()).toBe('waiting');
      expect(autoUpdater.checkForUpdates).not.toHaveBeenCalled();

      sort = 'idle';
      await settle(2_000);
      expect(phase()).toBe('ready');
    });

    it('goes on to install without asking again when the user chose that', async () => {
      updater.start('4.1.0', true);
      await settle(5_000);
      sort = 'idle';
      await settle(5_000);
      expect(hooks.quit).toHaveBeenCalledTimes(1);
    });

    it('does not install a downloaded update until it ends', async () => {
      sort = 'idle';
      await downloadedUpdate();
      sort = 'running';
      updater.installDownloaded();
      await settle(600_000);
      expect(phase()).toBe('waiting');
      expect(hooks.quit).not.toHaveBeenCalled();

      sort = 'idle';
      await settle(5_000);
      expect(hooks.quit).toHaveBeenCalledTimes(1);
    });

    it('can be called off', async () => {
      updater.start('4.1.0', true);
      await settle(5_000);
      updater.cancel();
      expect(phase()).toBe('idle');

      sort = 'idle';
      await settle(60_000);
      expect(phase()).toBe('idle');
      expect(autoUpdater.checkForUpdates).not.toHaveBeenCalled();
    });
  });

  it('waits after all when a sort starts at the last moment', async () => {
    await downloadedUpdate();
    hooks.onState.mockImplementation((state) => {
      if (state.phase === 'installing' && hooks.quit.mock.calls.length === 0 && sort === 'idle') sort = 'running';
    });
    updater.installDownloaded();
    await settle(1_000);
    expect(phase()).toBe('waiting');
    expect(hooks.quit).not.toHaveBeenCalled();

    hooks.onState.mockReset();
    sort = 'idle';
    await settle(5_000);
    expect(hooks.quit).toHaveBeenCalledTimes(1);
  });

  it('does not install when the organizer will not say whether a sort is running', async () => {
    await downloadedUpdate();
    sort = 'unknown';
    updater.installDownloaded();
    await settle(60_000);

    expect(updater.state()).toMatchObject({ phase: 'failed', downloaded: true });
    expect(updater.state().error).toMatch(/not answering/);
    expect(hooks.quit).not.toHaveBeenCalled();
  });

  it('stops a download that is called off', async () => {
    const found = offer('4.1.0');
    const download = deferred();
    autoUpdater.checkForUpdates.mockResolvedValue(found);
    autoUpdater.downloadUpdate.mockReturnValue(download.promise);
    updater.start('4.1.0', false);
    await settle();

    updater.cancel();
    expect(found.cancellationToken.cancel).toHaveBeenCalled();
    download.reject(new Error('cancelled'));
    await settle();
    expect(updater.state()).toMatchObject({ phase: 'idle', error: null });
  });

  it.each([
    ['is not newer', { isUpdateAvailable: false }],
    ['is another version', { updateInfo: { version: '4.2.0', files: [] } }],
    ['comes from elsewhere', { updateInfo: { version: '4.1.0', files: [{ url: 'https://evil.example/App.exe' }] } }],
    ['comes from another release', { updateInfo: { version: '4.1.0', files: [{ url: '../9.9.9/App.exe' }] } }],
  ])('downloads nothing when what the release offers %s', async (_, change) => {
    autoUpdater.checkForUpdates.mockResolvedValue(offer('4.1.0', change));
    updater.start('4.1.0', true);
    await settle();

    expect(phase()).toBe('failed');
    expect(autoUpdater.downloadUpdate).not.toHaveBeenCalled();
  });

  it.each([
    ['ERR_UPDATER_CHANNEL_FILE_NOT_FOUND', /no update for this computer/],
    ['ERR_CHECKSUM_MISMATCH', /damaged/],
    ['ENOSPC', /free space/],
    [undefined, /internet connection/],
  ])('explains %s in plain words, and can try again', async (code, message) => {
    autoUpdater.downloadUpdate.mockRejectedValueOnce(
      Object.assign(new Error('net::ERR at Object.<anonymous>'), { code })
    );
    updater.start('4.1.0', false);
    await settle();

    expect(phase()).toBe('failed');
    expect(updater.state().error).toMatch(message);
    expect(updater.state().error).not.toMatch(/net::|anonymous/);

    updater.start('4.1.0', false);
    await settle();
    expect(updater.state()).toMatchObject({ phase: 'ready', error: null });
  });

  it('survives an updater that cannot even be loaded', async () => {
    create({
      load: () => {
        throw new Error("Cannot find module 'electron-updater'");
      },
    });
    updater.start('4.1.0', false);
    await settle();
    expect(phase()).toBe('failed');
  });
});

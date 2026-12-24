// @vitest-environment node
import { EventEmitter } from 'node:events';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);
const FAKED = {
  electron: 'electron',
  backend: './backend',
  loginItem: './login-item',
  menu: './menu',
  updater: './updater',
  windowState: './window-state',
};

/** Puts `exports` in place of what `require(name)` gives main.js. */
function fake(name, exports) {
  const id = require.resolve(name);
  require.cache[id] = { id, filename: id, loaded: true, exports };
}

describe('the desktop app starting', () => {
  const platform = Object.getOwnPropertyDescriptor(process, 'platform');
  // What main.js listens to outside Electron.
  const outside = [
    [process, 'SIGINT'],
    [process, 'SIGTERM'],
    [process.stdout, 'error'],
    [process.stderr, 'error'],
  ];
  let listeners;
  let app;
  let events;
  let window;
  let hooks;
  let handlers;
  let dialog;
  let notices;
  let settings;
  let sortRunning;
  let userData;
  let launchedAtLogin;
  let windowState;
  let keepWindowState;

  beforeEach(() => {
    userData = fs.mkdtempSync(path.join(os.tmpdir(), 'main-test-'));
    listeners = outside.map(([emitter, event]) => emitter.listeners(event));
    vi.spyOn(console, 'log').mockImplementation(() => {});
    events = [];
    handlers = {};
    notices = [];
    settings = null;
    sortRunning = false;
    launchedAtLogin = false;
    windowState = { bounds: {}, maximized: false };
    keepWindowState = vi.fn();
    dialog = { showOpenDialog: vi.fn(), showMessageBox: vi.fn(async () => ({ response: 0 })) };

    class Notification extends EventEmitter {
      static isSupported = () => true;
      show = vi.fn();

      constructor(options) {
        super();
        notices.push(Object.assign(this, options));
      }
    }

    class Tray {
      setToolTip() {}
      setContextMenu() {}
      on() {}
      destroy() {}
    }

    class BrowserWindow extends EventEmitter {
      constructor(options) {
        super();
        events.push('window');
        this.options = options;
        this.webContents = Object.assign(new EventEmitter(), {
          send: vi.fn(),
          reload: vi.fn(),
          setWindowOpenHandler: vi.fn(),
        });
        this.loadURL = vi.fn();
        this.isDestroyed = () => false;
        this.isVisible = () => false;
        this.isMinimized = () => false;
        this.setBounds = vi.fn();
        this.show = vi.fn(() => this.emit('show'));
        this.hide = vi.fn();
        this.focus = vi.fn();
        this.maximize = vi.fn();
        window = this;
      }
    }

    app = Object.assign(new EventEmitter(), {
      isPackaged: true,
      requestSingleInstanceLock: vi.fn(() => true),
      whenReady: () => Promise.resolve(),
      getPath: () => userData,
      getVersion: () => '4.0.0',
      quit: vi.fn(),
      relaunch: vi.fn(),
    });
    fake(FAKED.electron, {
      app,
      BrowserWindow,
      Menu: { buildFromTemplate: () => ({}) },
      Notification,
      Tray,
      dialog,
      ipcMain: {
        handle: (channel, handler) => {
          handlers[channel] = handler;
        },
        on: vi.fn(),
      },
      nativeImage: { createFromPath: () => ({}) },
      nativeTheme: new EventEmitter(),
      powerMonitor: new EventEmitter(),
      session: { defaultSession: { setSpellCheckerLanguages: (languages) => events.push(['spelling', languages]) } },
    });
    fake(FAKED.backend, {
      start: async (given) => {
        hooks = given;
      },
      stop: vi.fn(),
      stoppedForGood: () => false,
      isSortRunning: async () => sortRunning,
      cancelSortAndWait: async () => {},
      waitUntilReady: async () => true,
      request: async () => settings,
    });
    fake(FAKED.loginItem, {
      HIDDEN_ARG: '--hidden',
      launchedAtLogin: () => launchedAtLogin,
      ownAppImage: () => undefined,
      setOpenAtLogin: vi.fn(),
    });
    fake(FAKED.menu, { createMenu: () => events.push('menu') });
    fake(FAKED.updater, { createUpdater: () => ({}), installMethod: () => null });
    fake(FAKED.windowState, { keepWindowState, readWindowState: () => windowState });
  });

  afterEach(() => {
    [...Object.values(FAKED), './main'].forEach((name) => delete require.cache[require.resolve(name)]);
    outside.forEach(([emitter, event], index) =>
      emitter.listeners(event).forEach((listener) => {
        if (!listeners[index].includes(listener)) emitter.off(event, listener);
      })
    );
    Object.defineProperty(process, 'platform', platform);
    vi.restoreAllMocks();
    fs.rmSync(userData, { recursive: true, force: true });
  });

  async function start(on) {
    Object.defineProperty(process, 'platform', { ...platform, value: on });
    require('./main');
    await vi.waitFor(() => expect(events).toContain('window'));
  }

  /** Lets everything that does not wait for an answer run its course. */
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  it.each(['win32', 'linux'])('asks for no spell-check dictionary before there is a window (%s)', async (on) => {
    await start(on);
    expect(events).toEqual(['menu', ['spelling', []], 'window']);
  });

  it('asks for none in the session the updater makes for itself either', async () => {
    await start('linux');
    const setSpellCheckerLanguages = vi.fn();
    app.emit('session-created', { setSpellCheckerLanguages });
    expect(setSpellCheckerLanguages).toHaveBeenCalledWith([]);
  });

  it('leaves the spell checker of macOS alone', async () => {
    await start('darwin');
    expect(events).toEqual(['menu', 'window']);
  });

  it.each(['stdout', 'stderr'])('goes on when nobody can read its log any more (%s)', async (output) => {
    await start('linux');
    // What Node.js reports for each write after the terminal the app was started from has been closed.
    expect(() => process[output].emit('error', new Error('write EIO'))).not.toThrow();
  });

  it('opens the window where it was, and maximised if it was', async () => {
    const bounds = { x: 50, y: 60, width: 900, height: 600 };
    windowState = { bounds, maximized: true };
    await start('linux');
    expect(window.options).toMatchObject(bounds);
    expect(window.setBounds).toHaveBeenCalledWith(bounds);
    expect(keepWindowState).toHaveBeenCalledWith(window, bounds);

    window.emit('ready-to-show');
    expect(window.maximize).toHaveBeenCalledTimes(1);
  });

  it('keeps a window that was maximised in the tray when it starts at sign-in, until it is opened', async () => {
    launchedAtLogin = true;
    windowState = { bounds: {}, maximized: true };
    await start('linux');
    window.emit('ready-to-show');
    // maximize() would show it.
    expect(window.maximize).not.toHaveBeenCalled();

    app.emit('second-instance', {}, ['app']);
    expect(window.show).toHaveBeenCalled();
    expect(window.maximize).toHaveBeenCalledTimes(1);
  });

  it('offers to make way for another version that is opened, and starts that one once it has quit', async () => {
    await start('linux');
    const [thisCopy] = app.requestSingleInstanceLock.mock.calls[0];
    expect(thisCopy).toEqual({ version: '4.0.0', program: process.execPath, args: process.argv.slice(1) });
    app.emit('second-instance', {}, ['app'], '/', thisCopy);
    expect(dialog.showMessageBox).not.toHaveBeenCalled();

    const newCopy = { version: '4.1.0', program: '/opt/New.AppImage', args: ['--no-sandbox'] };
    app.emit('second-instance', {}, ['app', '--hidden'], '/', newCopy);
    expect(dialog.showMessageBox).not.toHaveBeenCalled();

    app.emit('second-instance', {}, ['app'], '/', newCopy);
    app.emit('second-instance', {}, ['app'], '/', newCopy);
    await vi.waitFor(() => expect(app.quit).toHaveBeenCalled());
    expect(dialog.showMessageBox).toHaveBeenCalledTimes(1);
    expect(dialog.showMessageBox.mock.calls[0][0].message).toBe('Version 4.0.0 is still running');
    expect(app.relaunch).not.toHaveBeenCalled();

    app.emit('quit');
    expect(app.relaunch).toHaveBeenCalledWith({ execPath: '/opt/New.AppImage', args: ['--no-sandbox'] });
  });

  it('stays when it is told to, whatever version was opened', async () => {
    dialog.showMessageBox.mockResolvedValue({ response: 1 });
    await start('linux');
    app.emit('second-instance', {}, ['app'], '/', { version: '4.1.0', program: '/opt/New.AppImage', args: [] });
    await vi.waitFor(() => expect(dialog.showMessageBox).toHaveBeenCalled());
    expect(window.show).toHaveBeenCalled();
    expect(app.quit).not.toHaveBeenCalled();
  });

  describe('told to start another version while it still asks about a running sort', () => {
    let answerAboutSort;

    beforeEach(async () => {
      sortRunning = true;
      await start('linux');
      dialog.showMessageBox.mockReturnValueOnce(
        new Promise((resolve) => {
          answerAboutSort = (response) => resolve({ response });
        })
      );
      window.emit('close', { preventDefault: vi.fn() });
      await vi.waitFor(() => expect(dialog.showMessageBox).toHaveBeenCalledTimes(1));

      app.emit('second-instance', {}, ['app'], '/', { version: '4.1.0', program: '/opt/New.AppImage', args: [] });
      await settle();
      expect(dialog.showMessageBox.mock.calls.map(([{ message }]) => message)).toEqual([
        'A sort is still running',
        'Version 4.0.0 is still running',
      ]);
      expect(app.quit).not.toHaveBeenCalled();
    });

    it('starts it once the sort is stopped', async () => {
      answerAboutSort(1);
      await settle();
      expect(app.quit).toHaveBeenCalledTimes(1);
      app.emit('quit');
      expect(app.relaunch.mock.calls).toEqual([[{ execPath: '/opt/New.AppImage', args: [] }]]);
    });

    it.each([
      ['kept running', 0],
      ['not interrupted', 2],
    ])('forgets about it when the sort is %s', async (_, response) => {
      answerAboutSort(response);
      await settle();
      expect(app.quit).not.toHaveBeenCalled();

      sortRunning = false;
      handlers['app:quit']();
      await settle();
      expect(app.quit).toHaveBeenCalledTimes(1);
      app.emit('quit');
      expect(app.relaunch).not.toHaveBeenCalled();
    });
  });

  it('keeps the window on its page when the organizer was started again', async () => {
    await start('linux');
    expect(window.loadURL).toHaveBeenCalledTimes(1);

    hooks.onRestarted();
    // Opening the app's address again would go back to the page it starts on.
    expect(window.loadURL).toHaveBeenCalledTimes(1);
    expect(window.webContents.reload).toHaveBeenCalledTimes(1);
  });

  it('opens a file or folder dialog where the last one was, unless the page says where', async () => {
    await start('linux');
    dialog.showOpenDialog.mockResolvedValueOnce({ canceled: false, filePaths: [path.join('/home/me/OpenAudible', 'books.csv')] });
    expect(await handlers['dialog:openFile'](null, {})).toBe(path.join('/home/me/OpenAudible', 'books.csv'));

    dialog.showOpenDialog.mockResolvedValue({ canceled: true, filePaths: [] });
    expect(await handlers['dialog:openFolder'](null, {})).toBeNull();
    expect(await handlers['dialog:openFolder'](null, { defaultPath: '/media/books' })).toBeNull();

    const openedIn = dialog.showOpenDialog.mock.calls.map(([, { defaultPath }]) => defaultPath);
    expect(openedIn).toEqual([undefined, path.normalize('/home/me/OpenAudible'), '/media/books']);
  });

  it('says in a message box that it is still running when macOS refuses the notification', async () => {
    settings = { keepRunningInBackground: true };
    await start('darwin');
    await vi.waitFor(() =>
      expect(window.webContents.send).toHaveBeenCalledWith('window:stays-in-background-changed', true)
    );
    window.emit('close', { preventDefault: vi.fn() });
    expect(window.hide).toHaveBeenCalled();
    expect(notices[0].show).toHaveBeenCalled();
    expect(dialog.showMessageBox).not.toHaveBeenCalled();

    notices[0].emit('failed', {}, 'Notifications are not allowed for this application');
    expect(dialog.showMessageBox).toHaveBeenCalledWith(expect.objectContaining({ message: notices[0].body }));
  });
});

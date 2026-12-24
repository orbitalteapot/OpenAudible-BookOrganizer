// @vitest-environment node
import { EventEmitter } from 'node:events';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);
const FAKED = { electron: 'electron', backend: './backend', loginItem: './login-item', updater: './updater' };

/** Puts `exports` in place of what `require(name)` gives main.js. */
function fake(name, exports) {
  const id = require.resolve(name);
  require.cache[id] = { id, filename: id, loaded: true, exports };
}

describe('the desktop app starting', () => {
  const platform = Object.getOwnPropertyDescriptor(process, 'platform');
  const signals = ['SIGINT', 'SIGTERM'];
  let listeners;
  let app;
  let events;
  let window;
  let hooks;
  let handlers;
  let dialog;
  let notices;
  let settings;
  let userData;

  beforeEach(() => {
    userData = fs.mkdtempSync(path.join(os.tmpdir(), 'main-test-'));
    listeners = signals.map((signal) => process.listeners(signal));
    vi.spyOn(console, 'log').mockImplementation(() => {});
    events = [];
    handlers = {};
    notices = [];
    settings = null;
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
    }

    class BrowserWindow extends EventEmitter {
      constructor() {
        super();
        events.push('window');
        this.webContents = Object.assign(new EventEmitter(), {
          send: vi.fn(),
          reload: vi.fn(),
          setWindowOpenHandler: vi.fn(),
        });
        this.loadURL = vi.fn();
        this.isDestroyed = () => false;
        this.isVisible = () => false;
        this.hide = vi.fn();
        window = this;
      }
    }

    app = Object.assign(new EventEmitter(), {
      isPackaged: true,
      requestSingleInstanceLock: () => true,
      whenReady: () => Promise.resolve(),
      getPath: () => userData,
      quit: vi.fn(),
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
      waitUntilReady: async () => true,
      request: async () => settings,
    });
    fake(FAKED.loginItem, {
      HIDDEN_ARG: '--hidden',
      launchedAtLogin: () => false,
      ownAppImage: () => undefined,
      setOpenAtLogin: vi.fn(),
    });
    fake(FAKED.updater, { createUpdater: () => ({}), installMethod: () => null });
  });

  afterEach(() => {
    [...Object.values(FAKED), './main'].forEach((name) => delete require.cache[require.resolve(name)]);
    signals.forEach((signal, index) =>
      process.listeners(signal).forEach((listener) => {
        if (!listeners[index].includes(listener)) process.off(signal, listener);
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

  it.each(['win32', 'linux'])('asks for no spell-check dictionary before there is a window (%s)', async (on) => {
    await start(on);
    expect(events).toEqual([['spelling', []], 'window']);
  });

  it('asks for none in the session the updater makes for itself either', async () => {
    await start('linux');
    const setSpellCheckerLanguages = vi.fn();
    app.emit('session-created', { setSpellCheckerLanguages });
    expect(setSpellCheckerLanguages).toHaveBeenCalledWith([]);
  });

  it('leaves the spell checker of macOS alone', async () => {
    await start('darwin');
    expect(events).toEqual(['window']);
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

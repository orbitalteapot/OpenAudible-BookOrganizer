// @vitest-environment node
import { EventEmitter } from 'node:events';
import { createRequire } from 'node:module';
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
  let events;
  let window;
  let hooks;

  beforeEach(() => {
    listeners = signals.map((signal) => process.listeners(signal));
    vi.spyOn(console, 'log').mockImplementation(() => {});
    events = [];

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
        window = this;
      }
    }

    const app = Object.assign(new EventEmitter(), {
      isPackaged: true,
      requestSingleInstanceLock: () => true,
      whenReady: () => Promise.resolve(),
      getPath: () => '/tmp',
      quit: vi.fn(),
    });
    fake(FAKED.electron, {
      app,
      BrowserWindow,
      ipcMain: { handle: vi.fn(), on: vi.fn() },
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
      request: async () => null,
    });
    fake(FAKED.loginItem, { HIDDEN_ARG: '--hidden', launchedAtLogin: () => false, ownAppImage: () => undefined });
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
});

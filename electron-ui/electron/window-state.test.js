// @vitest-environment node
import { EventEmitter } from 'node:events';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);
const MIN_SIZE = { minWidth: 720, minHeight: 560 };

describe('the window state', () => {
  let userData;
  let file;
  let areas;
  let keepWindowState;
  let readWindowState;

  beforeEach(() => {
    userData = fs.mkdtempSync(path.join(os.tmpdir(), 'window-state-'));
    file = path.join(userData, 'window-state.json');
    // The main screen, with a panel at the bottom, and a second one to the right of it.
    areas = [
      { x: 0, y: 0, width: 1920, height: 1040 },
      { x: 1920, y: 0, width: 1920, height: 1040 },
    ];
    const id = require.resolve('electron');
    require.cache[id] = {
      id,
      filename: id,
      loaded: true,
      exports: { app: { getPath: () => userData }, screen: { getDisplayMatching } },
    };
    ({ keepWindowState, readWindowState } = require('./window-state'));
  });

  afterEach(() => {
    ['electron', './window-state'].forEach((name) => delete require.cache[require.resolve(name)]);
    vi.useRealTimers();
    vi.restoreAllMocks();
    fs.rmSync(userData, { recursive: true, force: true });
  });

  /** As Electron's: the screen that most of `rect` is on, or the main one. */
  function getDisplayMatching(rect) {
    const shared = (start, size, otherStart, otherSize) =>
      Math.max(0, Math.min(start + size, otherStart + otherSize) - Math.max(start, otherStart));
    const [workArea] = areas
      .map((area) => [area, shared(rect.x, rect.width, area.x, area.width) * shared(rect.y, rect.height, area.y, area.height)])
      .reduce((best, next) => (next[1] > best[1] ? next : best));
    return { workArea };
  }

  function reopened(bounds) {
    fs.writeFileSync(file, JSON.stringify({ bounds, maximized: false }));
    return readWindowState(MIN_SIZE).bounds;
  }

  function openWindow(bounds, openedAt = {}) {
    const window = Object.assign(new EventEmitter(), {
      bounds,
      visible: true,
      minimized: false,
      maximized: false,
      fullScreen: false,
      destroyed: false,
      getBounds: () => window.bounds,
      isVisible: () => window.visible,
      isMinimized: () => window.minimized,
      isMaximized: () => window.maximized,
      isFullScreen: () => window.fullScreen,
      isDestroyed: () => window.destroyed,
    });
    keepWindowState(window, openedAt);
    return window;
  }

  it.each([
    ['on the main screen', { x: 50, y: 60, width: 900, height: 600 }],
    ['on the second screen', { x: 2000, y: 100, width: 1500, height: 900 }],
    ['filling a screen', { x: 0, y: 0, width: 1920, height: 1040 }],
  ])('puts the window back where it was (%s)', (_where, bounds) => {
    expect(reopened(bounds)).toEqual(bounds);
  });

  it.each([
    ['its title bar above the screen', { x: 100, y: -300, width: 900, height: 600 }, { x: 100, y: 0, width: 900, height: 600 }],
    ['mostly past the right edge', { x: 3800, y: 100, width: 900, height: 600 }, { x: 2940, y: 100, width: 900, height: 600 }],
    ['larger than its screen', { x: -10, y: -10, width: 5000, height: 4000 }, { x: 0, y: 0, width: 1920, height: 1040 }],
    ['smaller than it may be', { x: 5, y: 5, width: 1, height: 1 }, { x: 5, y: 5, width: 720, height: 560 }],
  ])('keeps all of it on the screen (%s)', (_what, saved, expected) => {
    expect(reopened(saved)).toEqual(expected);
  });

  it('opens in the middle of the main screen when the one it was on is gone', () => {
    areas.pop();
    expect(reopened({ x: 2000, y: 100, width: 1500, height: 900 })).toEqual({ width: 1500, height: 900 });
  });

  it('fits the window to a screen that is now scaled to twice the size', () => {
    areas = [{ x: 0, y: 0, width: 960, height: 520 }];
    // The least height there is stays; the title bar is at the top, within reach.
    expect(reopened({ x: 300, y: 200, width: 1320, height: 860 })).toEqual({ x: 0, y: 0, width: 960, height: 560 });
  });

  it.each([
    ['nothing', undefined],
    ['cut off', '{"bounds":{"x":50,'],
    ['empty', ''],
    ['null', 'null'],
    ['a list', '[]'],
    ['no bounds', '{"maximized":"yes"}'],
    ['words for numbers', '{"bounds":{"x":"50","y":null,"width":900,"height":600}}'],
  ])('opens as the first time when the file holds %s', (_what, content) => {
    if (content !== undefined) fs.writeFileSync(file, content);
    expect(readWindowState(MIN_SIZE)).toEqual({ bounds: {}, maximized: false });
  });

  it('writes down where the window ends up, also when the app is killed later', () => {
    vi.useFakeTimers();
    const window = openWindow({ x: 0, y: 0, width: 1320, height: 860 });
    for (const x of [10, 20, 30]) {
      window.bounds = { x, y: 60, width: 900, height: 600 };
      window.emit('move');
    }
    expect(fs.existsSync(file)).toBe(false);

    vi.advanceTimersByTime(1000);
    expect(readWindowState(MIN_SIZE)).toEqual({ bounds: { x: 30, y: 60, width: 900, height: 600 }, maximized: false });
  });

  it('keeps the size to go back to of a window that closes maximised', () => {
    const normal = { x: 50, y: 60, width: 900, height: 600 };
    const window = openWindow(normal);
    window.bounds = areas[0];
    window.maximized = true;
    window.emit('close');
    expect(readWindowState(MIN_SIZE)).toEqual({ bounds: normal, maximized: true });
  });

  it('opens a window maximised on the other screen there again', () => {
    const window = openWindow({ x: 50, y: 60, width: 900, height: 600 });
    window.bounds = areas[1];
    window.maximized = true;
    window.emit('close');
    expect(readWindowState(MIN_SIZE)).toEqual({ bounds: { x: 1970, y: 60, width: 900, height: 600 }, maximized: true });
  });

  it('does not let the window grow at every start on a screen scaled to 125%', () => {
    const asked = { x: 101, y: 103, width: 901, height: 601 };
    const window = openWindow({ x: 100, y: 102, width: 903, height: 603 }, asked);
    window.emit('close');
    expect(readWindowState(MIN_SIZE).bounds).toEqual(asked);

    window.bounds = { x: 100, y: 102, width: 1000, height: 603 };
    window.emit('close');
    expect(readWindowState(MIN_SIZE).bounds).toEqual(window.bounds);
  });

  it.each([
    ['in the tray', { visible: false }],
    ['minimised', { minimized: true }],
    ['full screen', { fullScreen: true }],
    ['gone', { destroyed: true }],
  ])('keeps what it knew once the window is %s', (_how, state) => {
    vi.useFakeTimers();
    const window = openWindow({ x: 50, y: 60, width: 900, height: 600 });
    window.maximized = true;
    window.emit('maximize');
    vi.advanceTimersByTime(1000);

    Object.assign(window, state, { maximized: false, bounds: { x: 0, y: 0, width: 800, height: 600 } });
    window.emit('unmaximize');
    vi.advanceTimersByTime(1000);
    window.emit('close');
    expect(readWindowState(MIN_SIZE)).toEqual({ bounds: { x: 50, y: 60, width: 900, height: 600 }, maximized: true });
  });

  it('closes all the same when the file cannot be written', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    const window = openWindow({ x: 50, y: 60, width: 900, height: 600 });
    fs.mkdirSync(file);
    expect(() => window.emit('close')).not.toThrow();
  });
});

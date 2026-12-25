// @vitest-environment node
import { createRequire } from 'node:module';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);

describe('createMenu', () => {
  const platform = Object.getOwnPropertyDescriptor(process, 'platform');
  let app;
  let Menu;

  beforeEach(() => {
    app = { isPackaged: true, name: 'openaudible-book-organizer' };
    Menu = { buildFromTemplate: (template) => template, setApplicationMenu: vi.fn() };
    const id = require.resolve('electron');
    require.cache[id] = { id, filename: id, loaded: true, exports: { app, Menu } };
  });

  afterEach(() => {
    ['electron', './menu'].forEach((name) => delete require.cache[require.resolve(name)]);
    Object.defineProperty(process, 'platform', platform);
  });

  /** The menu the app sets on the system `on`. */
  function menuOn(on) {
    Object.defineProperty(process, 'platform', { ...platform, value: on });
    require('./menu').createMenu();
    return Menu.setApplicationMenu.mock.calls[0][0];
  }

  const viewOf = (menu) => menu.find(({ label }) => label === 'View').submenu;

  it.each(['win32', 'linux', 'darwin'])('zooms on the keys that need no Shift and on the number pad (%s)', (on) => {
    const window = { webContents: { zoomLevel: 0 } };
    const levels = ['=', 'numadd', 'numsub', 'num0'].map((key) => {
      viewOf(menuOn(on))
        .find(({ accelerator }) => accelerator === `CommandOrControl+${key}`)
        .click({}, window);
      return window.webContents.zoomLevel;
    });
    expect(levels).toEqual([0.5, 1, 0.5, 0]);
  });

  it('shows on macOS what people know from other apps, under the name of the app', () => {
    const menu = menuOn('darwin');
    expect(menu.map(({ label, role }) => label ?? role)).toEqual([
      'OpenAudible Book Organizer',
      'fileMenu',
      'editMenu',
      'View',
      'windowMenu',
    ]);
    const shown = (submenu) => submenu.filter(({ visible, type }) => visible !== false && type !== 'separator');
    expect(shown(menu[0].submenu).map(({ label, role }) => label ?? role)).toEqual([
      'About OpenAudible Book Organizer',
      'services',
      'Hide OpenAudible Book Organizer',
      'hideOthers',
      'unhide',
      'Quit OpenAudible Book Organizer',
    ]);
    expect(shown(viewOf(menu)).map(({ role }) => role)).toEqual([
      'reload',
      'resetZoom',
      'zoomIn',
      'zoomOut',
      'togglefullscreen',
    ]);
    // macOS shows an item with a role even when it is meant to be hidden.
    expect(viewOf(menu).filter(({ role, visible }) => role && visible === false)).toEqual([]);
  });

  it('keeps the shortcuts of the developer tools where no menu is seen', () => {
    const menu = menuOn('linux');
    expect(menu.map(({ label, role }) => label ?? role)).toEqual(['fileMenu', 'editMenu', 'View', 'windowMenu']);
    expect(viewOf(menu).map(({ role }) => role)).toEqual(expect.arrayContaining(['forceReload', 'toggleDevTools']));
  });
});

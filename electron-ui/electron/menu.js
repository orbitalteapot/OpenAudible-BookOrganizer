/**
 * The application menu: Electron's default one, with the app's name and more keys to zoom with. Only macOS
 * shows it. The window is frameless, so on Windows and Linux only its shortcuts count.
 */
const { app, Menu } = require('electron');
const { APP_NAME } = require('./app-info');

/**
 * Another key that zooms. Electron's own take only a typed "+", which on many keyboards needs Shift, and
 * leave out the number pad. Without a role, because macOS shows an item that has one even when hidden.
 */
function zoomKey(key, changeLevel) {
  return {
    label: 'Zoom',
    accelerator: `CommandOrControl+${key}`,
    visible: false,
    click: (_item, window) => {
      if (window) window.webContents.zoomLevel = changeLevel(window.webContents.zoomLevel);
    },
  };
}

function createMenu() {
  const isMac = process.platform === 'darwin';
  // The roles would show the package's name, as app.name is that.
  const appMenu = {
    label: APP_NAME,
    submenu: [
      { role: 'about', label: `About ${APP_NAME}` },
      { type: 'separator' },
      { role: 'services' },
      { type: 'separator' },
      { role: 'hide', label: `Hide ${APP_NAME}` },
      { role: 'hideOthers' },
      { role: 'unhide' },
      { type: 'separator' },
      { role: 'quit', label: `Quit ${APP_NAME}` },
    ],
  };
  const viewMenu = {
    label: 'View',
    submenu: [
      { role: 'reload' },
      ...(isMac && app.isPackaged ? [] : [{ role: 'forceReload' }, { role: 'toggleDevTools' }]),
      { type: 'separator' },
      { role: 'resetZoom' },
      { role: 'zoomIn' },
      { role: 'zoomOut' },
      // As far as the roles go in one step.
      zoomKey('=', (level) => level + 0.5),
      zoomKey('numadd', (level) => level + 0.5),
      zoomKey('numsub', (level) => level - 0.5),
      zoomKey('num0', () => 0),
      { type: 'separator' },
      { role: 'togglefullscreen' },
    ],
  };

  Menu.setApplicationMenu(
    Menu.buildFromTemplate([
      ...(isMac ? [appMenu] : []),
      { role: 'fileMenu' },
      { role: 'editMenu' },
      viewMenu,
      { role: 'windowMenu' },
    ])
  );
}

module.exports = { createMenu };

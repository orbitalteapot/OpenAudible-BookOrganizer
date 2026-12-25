const {
  app,
  BrowserWindow,
  Menu,
  Notification,
  Tray,
  dialog,
  ipcMain,
  nativeImage,
  nativeTheme,
  powerMonitor,
  session,
  shell,
} = require('electron');
const path = require('path');
const { pathToFileURL } = require('url');
const fs = require('fs');
const { APP_NAME } = require('./app-info');
const backend = require('./backend');
const { HIDDEN_ARG, launchedAtLogin, ownAppImage, setOpenAtLogin } = require('./login-item');
const { createMenu } = require('./menu');
const { createUpdater, installMethod, isReleaseUrl } = require('./updater');
const { keepWindowState, readWindowState } = require('./window-state');

// The log goes to whatever started the app. Once that is gone, such as a terminal closed since, every write
// fails, and Electron would show that as "A JavaScript error occurred in the main process".
for (const output of [process.stdout, process.stderr]) output.on('error', () => {});

const DEV_SERVER_URL = 'http://localhost:5173';
const THEMES = new Set(['system', 'light', 'dark']);
// The page's canvas color in each theme (--color-canvas in src/index.css), so the window never flashes
// the wrong one before it paints.
const WINDOW_BACKGROUND = { dark: '#0e1513', light: '#f0f4f0' };
// How long "Stop sorting and quit" waits for the sort to wind down before quitting anyway.
const CANCEL_WAIT_MS = 5_000;
// Written once the "still running in the tray" notice has been shown, so it is shown only once.
const TRAY_NOTICE_MARKER = 'tray-notice-shown';
// A window that stops working again this soon after being reloaded is not reloaded again unasked.
const RECRASH_MS = 30_000;
// The layout sheds the sidebar labels and the optional table columns below this, so the
// window stays usable rather than needing a horizontal scrollbar.
const MIN_SIZE = { minWidth: 720, minHeight: 560 };

let mainWindow = null;
let tray = null;
let quitting = false;
// Whether the app is quitting, while that is being found out: the promise quitWhenSafe answers with.
let pendingQuit = null;
// What to do at the very end of that quit, such as starting another version.
let pendingAtQuit = null;
let otherVersionPromptOpen = false;
// The saved "Keep running in the background when the window is closed" setting.
let keepRunningInBackground = false;
// Chosen in the "A sort is still running" prompt; lasts until the app quits.
let keepRunningThisSession = false;
// The window was hidden on purpose (closed to the tray, or started at sign-in).
let hiddenInTray = false;
// Someone asked for the window (a second launch, the Dock) before startup had created it.
let showRequestedBeforeWindow = false;
// When the window's page last stopped working.
let lastPageCrash = 0;
// The backend has answered once. Until then a failure is reported as "did not start", not "stopped".
let backendReady = false;
// Where the last file or folder was chosen. A dialog that is not told where to open would open in
// Downloads every time: Electron no longer lets the system go back to where the last one was.
let lastPickedIn;
// Updates the app when the user asks for it; made once the app is ready.
let updater = null;

function isDev() {
  return !app.isPackaged;
}

function hasWindow() {
  return mainWindow !== null && !mainWindow.isDestroyed();
}

function windowBackground() {
  return nativeTheme.shouldUseDarkColors ? WINDOW_BACKGROUND.dark : WINDOW_BACKGROUND.light;
}

function syncWindowBackground() {
  if (hasWindow()) mainWindow.setBackgroundColor(windowBackground());
}

/** A message box over the window when the user can see it, free-standing when it is in the tray. */
function showMessage(options) {
  return hasWindow() && mainWindow.isVisible()
    ? dialog.showMessageBox(mainWindow, options)
    : dialog.showMessageBox(options);
}

function createWindow({ reveal }) {
  const { bounds, maximized } = readWindowState(MIN_SIZE);
  mainWindow = new BrowserWindow({
    width: 1320,
    height: 860,
    ...bounds,
    ...MIN_SIZE,
    frame: false,
    // Windows and macOS take the icon from the installed app; Linux shows the window's own, and so
    // does every system while the app runs from source.
    icon: path.join(__dirname, 'assets', 'icon.png'),
    backgroundColor: windowBackground(),
    show: false,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      nodeIntegration: false,
      contextIsolation: true,
    },
  });

  // Again, now that it is on its screen: when that is scaled differently from the main one, Windows and
  // macOS can get the size wrong the first time.
  mainWindow.setBounds(bounds);
  keepWindowState(mainWindow, bounds);

  mainWindow.loadURL(appUrl());
  keepWindowOnTheApp(mainWindow.webContents);
  mainWindow.webContents.on('render-process-gone', (_event, details) => onPageGone(details));
  // The title bar shows Quit while closing the window keeps the app running; it asks once it loads.
  mainWindow.webContents.on('did-finish-load', publishStaysInBackground);

  // Once it is shown, because maximize() shows a hidden window too, and one started at sign-in is to
  // stay in the tray.
  if (maximized) mainWindow.once('show', () => mainWindow?.maximize());
  if (reveal) mainWindow.once('ready-to-show', () => mainWindow?.show());
  mainWindow.on('close', onWindowClose);
  mainWindow.on('closed', () => {
    mainWindow = null;
  });
  // Windows is signing out or shutting down: never hold that up with a prompt.
  mainWindow.on('session-end', () => {
    quitting = true;
  });

  // The window is frameless, so the title bar draws its own maximise/restore glyph. Snapping the
  // window with an OS shortcut changes the state without going through our IPC, and the glyph
  // would keep showing the previous one until the button was clicked.
  const publishMaximized = () => {
    if (hasWindow()) {
      mainWindow.webContents.send('window:maximized-changed', mainWindow.isMaximized());
    }
  };
  mainWindow.on('maximize', publishMaximized);
  mainWindow.on('unmaximize', publishMaximized);
}

/**
 * The window only ever shows the app. A file dropped on it would otherwise replace the app with that
 * file (and the frameless window has no way back), and any page loaded there would get the preload
 * API: the file dialogs and the sign-in setting. Web links open in the browser instead.
 */
function keepWindowOnTheApp(webContents) {
  webContents.on('will-navigate', (event, url) => {
    if (!isAppPage(url)) event.preventDefault();
  });
  webContents.setWindowOpenHandler(({ url }) => {
    if (/^https?:\/\//i.test(url)) shell.openExternal(url);
    return { action: 'deny' };
  });
}

/**
 * The window is frameless, so its title bar and buttons are part of the page: a page that crashed
 * (out of memory, a GPU process failure) leaves a blank pane nobody can move, close or reload. It is
 * loaded again at once; if it stops working again straight away, the user chooses what happens.
 */
async function onPageGone({ reason }) {
  if (quitting || reason === 'clean-exit' || !hasWindow()) return;

  console.error(`The window's page stopped working (${reason})`);
  const again = Date.now() - lastPageCrash < RECRASH_MS;
  lastPageCrash = Date.now();
  if (again) {
    const { response } = await showMessage({
      type: 'error',
      title: APP_NAME,
      message: 'The Book Organizer window stopped working.',
      detail: 'A sort that is running carries on. Reload the window to continue, or quit the app.',
      buttons: ['Reload', 'Quit'],
      defaultId: 0,
      cancelId: 0,
      noLink: true,
    });
    // Quit can still be called off ("A sort is still running": Cancel, or Keep running); the window
    // must not be left blank, with no title bar to close it, when it is.
    if (response === 1 && (await quitWhenSafe())) return;
  }

  if (hasWindow()) mainWindow.loadURL(appUrl());
}

/** The page the window shows: the Vite dev server in development, the built page otherwise. */
function appUrl() {
  return isDev() ? DEV_SERVER_URL : pathToFileURL(path.join(__dirname, '../dist/index.html')).href;
}

/** `url` is the app's own page, reloaded or with a different #fragment. */
function isAppPage(url) {
  try {
    const page = new URL(appUrl());
    const target = new URL(url);
    return target.protocol === page.protocol && target.host === page.host && target.pathname === page.pathname;
  } catch {
    return false;
  }
}

function showWindow() {
  hiddenInTray = false;
  if (hasWindow()) {
    if (mainWindow.isMinimized()) mainWindow.restore();
    mainWindow.show();
    mainWindow.focus();
  } else {
    showRequestedBeforeWindow = true;
  }
  updateTray();
}

function hideToTray() {
  hiddenInTray = true;
  updateTray();
  if (hasWindow()) mainWindow.hide();
  announceTrayOnce();
}

function staysInBackground() {
  return keepRunningInBackground || keepRunningThisSession;
}

// ---------------------------------------------------------------------------------------------
// Tray

function createTray() {
  // macOS recolours a "...Template" image for the menu bar; elsewhere the icon brings its own colour.
  // Either way nativeImage picks up the @2x file on high-density screens.
  const iconFile = process.platform === 'darwin' ? 'trayTemplate.png' : 'tray.png';
  const created = new Tray(nativeImage.createFromPath(path.join(__dirname, 'assets', iconFile)));

  created.setToolTip(APP_NAME);
  created.setContextMenu(
    Menu.buildFromTemplate([
      { label: 'Open Book Organizer', click: () => showWindow() },
      { type: 'separator' },
      { label: 'Quit', click: () => quitWhenSafe() },
    ])
  );
  created.on('click', () => showWindow());
  return created;
}

/** The tray icon is there while the app may be running with no window to show for it. */
function updateTray() {
  const wanted = staysInBackground() || hiddenInTray;
  if (wanted && !tray) {
    tray = createTray();
  } else if (!wanted && tray) {
    tray.destroy();
    tray = null;
  }
  publishStaysInBackground();
}

/**
 * Tells the page whether closing the window keeps the app running, so its title bar can offer Quit.
 * The tray is not enough: stock GNOME shows no tray icons at all, and without a Quit in the window an
 * app told to keep running could then not be quit for the rest of the session.
 */
function publishStaysInBackground() {
  if (hasWindow()) mainWindow.webContents.send('window:stays-in-background-changed', staysInBackground());
}

/**
 * What the notice says about finding the app again. Linux desktops may show no tray icon (GNOME
 * without an extension), so there it does not promise one.
 */
function trayNotice() {
  if (process.platform === 'darwin') {
    return 'Book Organizer is still running in the menu bar. Use its icon there to open it again or to quit.';
  }
  if (process.platform === 'win32') {
    return 'Book Organizer is still running in the system tray. Use its icon there to open it again or to quit.';
  }
  return (
    'Book Organizer is still running in the background. Open it again from your apps (or its tray icon, ' +
    'if your desktop shows one) to bring the window back, and use Quit in its title bar to stop it.'
  );
}

/** Tells the user, once ever, that closing the window did not quit the app. */
function announceTrayOnce() {
  const marker = path.join(app.getPath('userData'), TRAY_NOTICE_MARKER);
  if (fs.existsSync(marker)) return;

  try {
    fs.writeFileSync(marker, '');
  } catch {
    // Worst case the notice shows again next time.
  }

  const body = trayNotice();
  if (process.platform === 'win32' && tray) {
    // Works without the app ID that Windows toast notifications need, so it also shows in development.
    tray.displayBalloon({ title: APP_NAME, content: body });
  } else if (Notification.isSupported()) {
    const notice = new Notification({ title: APP_NAME, body });
    // macOS shows notifications of signed apps only, and this one is not signed.
    notice.once('failed', () => showMessage({ type: 'info', title: APP_NAME, message: body }));
    notice.show();
  }
}

// ---------------------------------------------------------------------------------------------
// Closing and quitting

function onWindowClose(event) {
  if (quitting) return;

  event.preventDefault();
  if (staysInBackground()) {
    hideToTray();
  } else {
    quitWhenSafe();
  }
}

/** Asks what to do about the running sort: 'keep', 'stop' or 'cancel'. */
async function askAboutRunningSort() {
  const { response } = await showMessage({
    type: 'question',
    title: APP_NAME,
    message: 'A sort is still running',
    detail: 'Keep it running in the background and it finishes on its own, or stop it now and quit.',
    buttons: ['Keep running in the background', 'Stop sorting and quit', 'Cancel'],
    defaultId: 0,
    cancelId: 2,
    noLink: true,
  });
  return ['keep', 'stop', 'cancel'][response];
}

/**
 * Quits, but asks first when a sort is running, because quitting stops it partway through. Resolves
 * to whether the app is quitting: false when the user kept it running or called it off. `atQuit` is
 * called at the very end, when it does.
 */
function quitWhenSafe({ atQuit } = {}) {
  if (atQuit) pendingAtQuit = atQuit;
  // A second click on close or Quit while the question is up must not ask twice: one answer is for both.
  pendingQuit ??= askAndQuit().finally(() => {
    pendingQuit = null;
    pendingAtQuit = null;
  });
  return pendingQuit;
}

async function askAndQuit() {
  if (await backend.isSortRunning()) {
    const choice = await askAboutRunningSort();
    if (choice === 'cancel') return false;
    if (choice === 'keep') {
      keepRunningThisSession = true;
      hideToTray();
      return false;
    }
    await backend.cancelSortAndWait(CANCEL_WAIT_MS);
  }

  quitting = true;
  if (pendingAtQuit) app.once('quit', pendingAtQuit);
  app.quit();
  return true;
}

// ---------------------------------------------------------------------------------------------
// Settings from the page and the backend

function applyBackgroundOptions(options) {
  keepRunningInBackground = Boolean(options?.keepRunningInBackground);
  setOpenAtLogin(Boolean(options?.openAtLogin));
  updateTray();
}

/** So the tray and the sign-in entry match the saved settings before the page has even loaded. */
async function applySavedBackgroundOptions() {
  const settings = await backend.request('/api/settings');
  if (settings) applyBackgroundOptions(settings);
}

/**
 * What the page may say about a file or folder dialog: what it is for (the title, and the message
 * macOS shows in the sheet), the button that accepts, and where it opens. Only strings are taken.
 */
function pickerOptions(request) {
  const options = {};
  for (const key of ['title', 'message', 'buttonLabel', 'defaultPath']) {
    if (typeof request?.[key] === 'string' && request[key]) options[key] = request[key];
  }
  return options;
}

/** Shows a file or folder dialog; resolves to the chosen path, or null when there is none. */
async function pick(request, options) {
  if (!hasWindow()) return null;

  const result = await dialog.showOpenDialog(mainWindow, {
    defaultPath: lastPickedIn,
    ...pickerOptions(request),
    ...options,
  });
  if (result.canceled) return null;

  const [chosen] = result.filePaths;
  lastPickedIn = path.dirname(chosen);
  return chosen;
}

function registerIpcHandlers() {
  ipcMain.handle('dialog:openFile', (_, request) =>
    pick(request, {
      properties: ['openFile'],
      filters: Array.isArray(request?.filters) ? request.filters : [{ name: 'CSV Files', extensions: ['csv'] }],
    })
  );
  // createDirectory: macOS only offers "New Folder" with it, and a first destination is often a
  // folder that has yet to be made.
  ipcMain.handle('dialog:openFolder', (_, request) =>
    pick(request, { properties: ['openDirectory', 'createDirectory'] })
  );

  ipcMain.handle('window:minimize', withWindow((window) => window.minimize()));
  ipcMain.handle(
    'window:maximize',
    withWindow((window) => (window.isMaximized() ? window.unmaximize() : window.maximize()))
  );
  ipcMain.handle('window:close', withWindow((window) => window.close()));
  ipcMain.handle('window:isMaximized', withWindow((window) => window.isMaximized()));
  ipcMain.handle('window:staysInBackground', () => staysInBackground());

  ipcMain.handle('app:quit', () => quitWhenSafe());
  // The port is picked at launch, and again whenever the backend is restarted, so the page cannot
  // know it in advance; preload.js asks each time the page loads.
  ipcMain.on('backend:url', (event) => {
    event.returnValue = backend.url() ?? '';
  });
  ipcMain.handle('backend:stopped', () => backendStoppedReason());
  ipcMain.handle('app:setBackgroundOptions', (_, options) => applyBackgroundOptions(options));
  ipcMain.handle('app:setTheme', (_, theme) => {
    if (!THEMES.has(theme)) return;
    nativeTheme.themeSource = theme;
    syncWindowBackground();
  });

  ipcMain.handle('update:state', () => updater.state());
  ipcMain.handle('update:start', (_, request) => updater.start(request?.version, request?.thenInstall === true));
  ipcMain.handle('update:install', () => updater.installDownloaded());
  ipcMain.handle('update:cancel', () => updater.cancel());
  ipcMain.handle('update:openReleasePage', (_, url) => {
    if (isReleaseUrl(url)) shell.openExternal(url);
  });
}

// ---------------------------------------------------------------------------------------------
// Updating the app

function createAppUpdater() {
  const appImage = ownAppImage();
  return createUpdater({
    method: installMethod({
      packaged: app.isPackaged,
      platform: process.platform,
      resourcesPath: process.resourcesPath,
      appImage,
    }),
    program: process.execPath,
    appImage,
    getSortState,
    quit: (atQuit) => quitWhenSafe({ atQuit }),
    relaunch: relaunchOnQuit,
    onState: (state) => {
      if (hasWindow()) mainWindow.webContents.send('update:state-changed', state);
    },
  });
}

/**
 * 'running', 'idle' or 'unknown'. Unlike quitting, updating can wait, so an organizer that does not
 * answer is not taken to be idle; one that has stopped for good is, and an update may be the cure.
 */
async function getSortState() {
  if (backend.stoppedForGood()) return 'idle';
  const status = await backend.request('/api/sort/progress');
  if (!status) return 'unknown';
  return status.state === 'running' ? 'running' : 'idle';
}

function withWindow(action) {
  return () => (hasWindow() ? action(mainWindow) : null);
}

// ---------------------------------------------------------------------------------------------
// Backend problems

/** Why the backend has stopped with nothing left to start it again, or null while it runs or restarts. */
function backendStoppedReason() {
  return backend.stoppedForGood() ? backend.failure() : null;
}

/**
 * The backend exited and was started again on a new port. The page only learns the port as it loads
 * (see preload.js), so it is loaded again, and picks up where the new backend is. Reloaded rather than
 * sent to appUrl(), which would leave the page the window is on (#sort) for the opening one.
 */
function onBackendRestarted() {
  if (hasWindow()) mainWindow.webContents.reload();
}

/**
 * Opens the app again once this copy has quit. Never hidden in the tray, even when this launch was a
 * sign-in start. An AppImage is started again from its file: the program Electron would restart lives
 * in the AppImage's mount, which is gone by the time the relauncher, waiting for this copy to exit,
 * starts it.
 */
function relaunchOnQuit(appImage = ownAppImage()) {
  app.relaunch({
    ...(appImage && { execPath: appImage }),
    args: process.argv.slice(1).filter((arg) => arg !== HIDDEN_ARG),
  });
}

/**
 * Quits and opens the app again. Only asked for once the backend has stopped for good, so there is
 * no sort to ask about.
 */
function relaunchApp() {
  quitting = true;
  relaunchOnQuit();
  app.quit();
}

/**
 * Opening the app again is how people restart it, and what the messages about a backend that stopped
 * ask for; with the window closed to the tray, it would otherwise bring back this same copy, still
 * without the backend and without automatic sorting. Windows and Linux start a second copy for it,
 * macOS reopens this one (see 'activate').
 */
function onOpenedAgain({ hidden = false, copy } = {}) {
  if (!hidden && copy && copy.version !== app.getVersion()) {
    showWindow();
    offerOtherVersion(copy);
    return;
  }
  if (backendStoppedReason()) {
    relaunchApp();
    return;
  }
  // The sign-in entry firing while the app already runs should not pop the window up.
  if (!hidden) showWindow();
}

/**
 * Another version was opened, usually one just installed by hand. Only one can run at a time, so without
 * a word this one would come up in its place, and look like the new one.
 */
async function offerOtherVersion({ version, program, args }) {
  if (otherVersionPromptOpen) return;
  otherVersionPromptOpen = true;

  try {
    const { response } = await showMessage({
      type: 'question',
      title: APP_NAME,
      message: `Version ${app.getVersion()} is still running`,
      detail: `You opened version ${version}, and only one can run at a time. Quit this one and start version ${version}?`,
      buttons: [`Start version ${version}`, `Keep version ${app.getVersion()}`],
      defaultId: 0,
      cancelId: 1,
      noLink: true,
    });
    if (response === 0) await quitWhenSafe({ atQuit: () => app.relaunch({ execPath: program, args }) });
  } finally {
    otherVersionPromptOpen = false;
  }
}

/** The backend was left stopped: the page stops saying it is still trying, and the user is told. */
function onBackendStoppedForGood(reason) {
  if (hasWindow()) mainWindow.webContents.send('backend:stopped', reason);
  reportBackendStopped(reason);
}

// Worded as the page words it: the user knows "Book Organizer", not a backend or an exit code.
async function reportBackendStopped(reason) {
  // Before it first answered, startup reports the failure itself (reportBackendDidNotStart).
  if (quitting || !hasWindow() || !backendReady) return;

  // It may have died while the app sat in the tray; the user needs to see this either way.
  showWindow();
  await offerRestart({
    title: 'Book Organizer stopped working',
    message: 'Book Organizer stopped working.',
    detail: `Sorting and your library are unavailable until the app is restarted. ${reason}`,
  });
}

function reportBackendDidNotStart() {
  console.error('Backend did not start in time');
  const stopped = backendStoppedReason();
  if (stopped && hasWindow()) mainWindow.webContents.send('backend:stopped', stopped);
  return offerRestart({
    title: "Book Organizer didn't start",
    message: "Book Organizer didn't start.",
    detail:
      backend.failure() ||
      'It did not respond within a minute. Restart the app; if this keeps happening, reinstall it.',
  });
}

/** An error message box whose Restart button opens the app again. */
async function offerRestart({ title, message, detail }) {
  const { response } = await showMessage({
    type: 'error',
    title,
    message,
    detail,
    buttons: ['Restart', 'Not now'],
    defaultId: 0,
    cancelId: 1,
    noLink: true,
  });
  if (response === 0 && !quitting) relaunchApp();
}

// ---------------------------------------------------------------------------------------------
// Startup

// One copy owns the tray, the schedule and the settings file; a second launch just brings it forward.
// It is told which copy that was, as it may be another version.
const thisCopy = {
  version: app.getVersion(),
  program: ownAppImage() ?? process.execPath,
  args: process.argv.slice(1),
};
if (!app.requestSingleInstanceLock(thisCopy)) {
  // Nothing is running in this copy, so there is nothing to ask about.
  quitting = true;
  app.quit();
} else {
  app.on('second-instance', (_event, argv, _folder, copy) =>
    onOpenedAgain({ hidden: argv.includes(HIDDEN_ARG), copy })
  );

  // macOS: opening the app from the Dock, Launchpad or Finder while it runs is not a second copy but
  // this event, which also brings back a window that was closed to the menu bar.
  app.on('activate', () => onOpenedAgain());

  app.whenReady().then(async () => {
    updater = createAppUpdater();
    registerIpcHandlers();
    createMenu();
    nativeTheme.on('updated', syncWindowBackground);
    // Before there is a window: Electron would otherwise download a spell-check dictionary from Google,
    // for an app with nothing to spell. macOS has a spell checker of its own, and no languages to set.
    // The updater downloads in a session of its own, made once an update is asked for.
    if (process.platform !== 'darwin') {
      session.defaultSession.setSpellCheckerLanguages([]);
      app.on('session-created', (created) => created.setSpellCheckerLanguages([]));
    }
    // macOS and Linux are shutting down: never hold that up with a prompt.
    powerMonitor.on('shutdown', () => {
      quitting = true;
    });
    // Ctrl+C in the launching terminal or a service manager stopping the app: never hold that up
    // with a prompt. The signal usually reaches the backend too, and it is already cancelling its
    // run. Registered once ready, because Electron replaces earlier handlers with its own during
    // startup, and that one quits through before-quit's prompt.
    for (const signal of ['SIGINT', 'SIGTERM']) {
      process.on(signal, () => {
        quitting = true;
        app.quit();
      });
    }

    await backend.start({
      packaged: app.isPackaged,
      settingsPath: path.join(app.getPath('userData'), 'settings.json'),
      onRestarted: onBackendRestarted,
      onStoppedForGood: onBackendStoppedForGood,
    });

    // The window comes up at once, without waiting for the backend: it can take a while to answer
    // (the copy that just quit still letting go of the settings file, a virus scan of a new install),
    // and the page says "Starting the organizer…" meanwhile instead of nothing appearing at all.
    // Started at sign-in, it waits in the tray, unless the user opened the app in the meantime.
    const startHidden = launchedAtLogin() && !showRequestedBeforeWindow;
    createWindow({ reveal: !startHidden });
    if (startHidden) {
      hiddenInTray = true;
      updateTray();
    }

    console.log('Waiting for backend...');
    backendReady = await backend.waitUntilReady();
    if (backendReady) {
      await applySavedBackgroundOptions();
    } else {
      // Shown even after a sign-in start, or the problem would sit unseen in the tray.
      showWindow();
      reportBackendDidNotStart();
    }
  });
}

app.on('window-all-closed', () => {
  quitting = true;
  backend.stop();
  app.quit();
});

app.on('before-quit', (event) => {
  // Cmd+Q, Dock Quit and the default menu's Quit call app.quit() directly; send them through the
  // same "A sort is still running" question as every other quit.
  if (!quitting) {
    event.preventDefault();
    quitWhenSafe();
    return;
  }
  backend.stop();
});

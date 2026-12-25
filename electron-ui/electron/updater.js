/**
 * Updating the desktop app, at the user's request only.
 *
 * Which version is newest is the backend's to say (GET /api/update), for every edition alike. The page
 * asks here for that exact version; electron-updater downloads it from this project's release, checks
 * it against the checksum published with it, and installs it. Nothing is downloaded or installed
 * without a click, and no download or installation begins while a sort is running.
 */
const fs = require('fs');
const path = require('path');

const REPOSITORY_URL = 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer';
const VERSION = /^(0|[1-9]\d{0,5})(\.(0|[1-9]\d{0,5})){2}(-[0-9A-Za-z][0-9A-Za-z.-]{0,63})?$/;

/** How often to look whether the sort has ended. */
const SORT_POLL_MS = 2_000;
/** How many times in a row the organizer may not say whether a sort is running before giving up. */
const MAX_UNANSWERED = 10;
/** Long enough for the page to show that the installation has begun: some of them block this process. */
const PAINT_MS = 300;

const NOTHING_ASKED = {
  // 'idle', 'starting', 'waiting' (for a sort to end), 'downloading', 'ready', 'installing',
  // 'installed' (but the app has yet to restart) or 'failed'.
  phase: 'idle',
  // The version it is about, and whether that one is on this computer already.
  version: null,
  downloaded: false,
  // It goes on to install the update and restart the app, without asking again.
  thenInstall: false,
  // Of the download; percent is null while there is nothing to measure.
  percent: null,
  transferred: 0,
  total: 0,
  error: null,
};

/** `value` is a version as this project's releases are named: "4.1.0", "4.1.0-beta.1". */
function isVersion(value) {
  return typeof value === 'string' && VERSION.test(value);
}

/** `value` is the address of a page about this project's releases, and nothing else on the web. */
function isReleaseUrl(value) {
  if (typeof value !== 'string' || !URL.canParse(value)) return false;
  // Parsed first, so that "/releases/../../" has already been resolved to where it really leads.
  const { origin, username, password, pathname } = new URL(value);
  if (username || password) return false;
  const page = `${origin}${pathname}`.toLowerCase();
  const releases = `${REPOSITORY_URL}/releases`.toLowerCase();
  return page === releases || page.startsWith(`${releases}/`);
}

/**
 * How an update of this copy of the app is installed:
 *   'installer'  Windows: the new version's installer takes over once the app has quit
 *   'appImage'   the AppImage file is replaced
 *   'package'    the .deb or .rpm is installed by the package manager, which asks for a password
 * Null when it has to be done by hand from the release page: on macOS, which refuses to replace an app
 * that is not signed, and for a copy that was not installed from a release.
 */
function installMethod({ packaged, platform, resourcesPath, appImage }) {
  if (!packaged) return null;
  if (platform === 'win32') return 'installer';
  if (platform !== 'linux') return null;
  if (appImage) return 'appImage';
  try {
    // electron-builder names the kind of package in this file.
    const type = fs.readFileSync(path.join(resourcesPath, 'package-type'), 'utf8').trim();
    return type === 'deb' || type === 'rpm' ? 'package' : null;
  } catch {
    return null;
  }
}

/**
 * electron-updater's part for `method`. Left to choose for itself it takes any copy with the APPIMAGE
 * variable set for an AppImage, and would replace the file that names; but the variable is inherited, so
 * that can be another app's. Loaded only once an update is asked for.
 */
function loadAutoUpdater(method) {
  const electronUpdater = require('electron-updater');
  return method === 'appImage' ? new electronUpdater.AppImageUpdater() : electronUpdater.autoUpdater;
}

/** A failure whose message is meant for the user. */
class UpdateError extends Error {}

const NOT_SO_FAR = 'Nothing has been changed.';

/** What to tell the user about an error from the download. */
function downloadFailure(error) {
  if (error instanceof UpdateError) return error.message;
  switch (error?.code) {
    case 'ERR_UPDATER_CHANNEL_FILE_NOT_FOUND':
    case 'ERR_UPDATER_NO_FILES_PROVIDED':
    case 'ERR_UPDATER_INVALID_UPDATE_INFO':
      return `This release has no update for this computer that can be installed from here. ${NOT_SO_FAR}`;
    case 'ERR_CHECKSUM_MISMATCH':
    case 'ERR_UPDATER_INVALID_SIGNATURE':
      return `The downloaded update was damaged, so it was thrown away. ${NOT_SO_FAR}`;
    case 'ENOSPC':
      return `There is not enough free space on this computer to download the update. ${NOT_SO_FAR}`;
    default:
      return `The update could not be downloaded. Check your internet connection. ${NOT_SO_FAR}`;
  }
}

/** The same for an update that was downloaded but could not be put in place. */
function installFailure(error) {
  return error instanceof UpdateError ? error.message : 'The update could not be installed.';
}

/** Replacing the file starts with deleting it, so whatever could stop the new one is looked at first. */
function checkAppImageCanBeReplaced(appImage, update) {
  const folder = path.dirname(appImage);
  try {
    fs.accessSync(folder, fs.constants.W_OK);
  } catch {
    throw new UpdateError(`Book Organizer is not allowed to change files in ${folder}. ${NOT_SO_FAR}`);
  }
  const { bavail, bsize } = fs.statfsSync(folder);
  if (bavail * bsize < fs.statSync(update).size) {
    throw new UpdateError(`There is not enough free space in ${folder} for the new version. ${NOT_SO_FAR}`);
  }
}

/** Differs once a file has been replaced by another, even one that is the same inside. */
function fileIdentity(file) {
  const { ino, ctimeMs } = fs.statSync(file);
  return `${ino} ${ctimeMs}`;
}

/**
 * `method` is what installMethod answered; the rest is how the updater reaches the app:
 *   program             the file this copy runs from, which a new package replaces
 *   appImage            the AppImage it is in, when it is in one
 *   load(method)        electron-updater's part, as loadAutoUpdater answers it
 *   getSortState()      resolves to 'running', 'idle', or 'unknown' when the organizer does not answer
 *   quit(atQuit)        quits as Quit does, calling `atQuit` at the very end; false when it was called off
 *   relaunch(appImage)  has the app open again, from `appImage` when that is given; called as it quits
 *   onState(state)      called with every change of `state()`
 */
function createUpdater({
  method,
  program,
  appImage = null,
  load = loadAutoUpdater,
  getSortState,
  quit,
  relaunch,
  onState,
}) {
  let state = { ...NOTHING_ASKED, method };
  // What the user last asked for. Work that finds it is no longer the current job stops there.
  let job = null;
  let updater = null;
  // The update that is on this computer, ready to be installed.
  let downloaded = null;

  function publish(change) {
    state = { ...state, ...change };
    state.downloaded = downloaded !== null && downloaded.version === state.version;
    onState(state);
  }

  const isCurrent = (candidate) => job === candidate;

  function finish(change) {
    job = null;
    publish({ thenInstall: false, percent: null, ...change });
  }

  function getAutoUpdater() {
    if (updater) return updater;

    const loaded = load(method);
    loaded.autoDownload = false;
    // Installed on "Restart to update" only, never because the app happened to be quit.
    loaded.autoInstallOnAppQuit = false;
    loaded.allowDowngrade = false;
    loaded.disableWebInstaller = true;
    // electron-updater would send a number of its own making that is different on every computer, for
    // releases offered to some users first. There are none, and nobody needs to be told apart.
    loaded.requestHeaders = { 'User-Agent': 'openaudible-book-organizer', 'x-user-staging-id': 'none' };
    loaded.logger = {
      info: (message) => console.log(`[update] ${message}`),
      warn: (message) => console.warn(`[update] ${message}`),
      error: (message) => console.error(`[update] ${message}`),
    };
    loaded.on('download-progress', ({ percent, transferred, total }) => {
      if (state.phase === 'downloading') publish({ percent, transferred, total });
    });
    updater = loaded;
    return updater;
  }

  /** Resolves true once no sort is running, or false when the update was called off meanwhile. */
  async function sortIsDone(current) {
    let unanswered = 0;
    for (;;) {
      const sort = await getSortState();
      if (!isCurrent(current)) return false;
      if (sort === 'idle') return true;

      unanswered = sort === 'running' ? 0 : unanswered + 1;
      if (unanswered > MAX_UNANSWERED) {
        throw new UpdateError(
          `The organizer is not answering, so it is not certain that no sort is running. ${NOT_SO_FAR}`
        );
      }
      if (sort === 'running' && state.phase !== 'waiting') publish({ phase: 'waiting', percent: null });
      await new Promise((resolve) => setTimeout(resolve, SORT_POLL_MS));
      if (!isCurrent(current)) return false;
    }
  }

  /** Downloads exactly `version`: what the user read about and agreed to, not whatever is newest by now. */
  async function download(current, version) {
    const autoUpdater = getAutoUpdater();
    const folder = `${REPOSITORY_URL}/releases/download/${version}/`;
    // GitHub does not answer a request for several parts of a file at once.
    autoUpdater.setFeedURL({ provider: 'generic', url: folder, channel: 'latest', useMultipleRangeRequest: false });

    const found = await autoUpdater.checkForUpdates();
    if (!isCurrent(current)) return;
    const files = found?.updateInfo?.files ?? [];
    const isAsAsked =
      found?.isUpdateAvailable &&
      found.updateInfo.version === version &&
      files.every(({ url }) => new URL(url, folder).href.startsWith(folder));
    if (!isAsAsked) {
      throw new UpdateError(`Version ${version} cannot be installed over this one from here. ${NOT_SO_FAR}`);
    }

    current.cancellation = found.cancellationToken;
    const [file] = await autoUpdater.downloadUpdate(found.cancellationToken);
    downloaded = { version, file };
  }

  async function install(current) {
    const { version, file } = downloaded;
    for (;;) {
      if (!(await sortIsDone(current))) return;
      if (!fs.existsSync(file)) {
        downloaded = null;
        throw new UpdateError(`The downloaded update is no longer there. Download it again. ${NOT_SO_FAR}`);
      }
      if (method === 'appImage') checkAppImageCanBeReplaced(appImage, file);
      publish({ phase: 'installing', percent: null });
      await new Promise((resolve) => setTimeout(resolve, PAINT_MS));
      // An automatic sort can start at any moment, so this is asked last of all.
      if ((await getSortState()) === 'idle') break;
      publish({ phase: 'waiting' });
    }

    const autoUpdater = getAutoUpdater();
    if (method === 'installer') {
      // The installer replaces the files of a running app by ending it, so it starts when the app has quit.
      // Not silently: it shows how far it is, and what went wrong, with no app there to do so.
      if (!(await quit(() => autoUpdater.install(false, true)))) finish({ phase: 'ready' });
      return;
    }

    const before = fileIdentity(program);
    let failure = null;
    let newAppImage = appImage;
    const onError = (error) => {
      failure = error;
    };
    const onRenamed = (renamed) => {
      newAppImage = renamed;
    };
    autoUpdater.on('error', onError);
    autoUpdater.on('appimage-filename-updated', onRenamed);
    try {
      // Not quitAndInstall, which quits the app before it can be seen whether that was right. Only that
      // one clears the mark of an earlier attempt, and with the mark set nothing is installed again.
      autoUpdater.quitAndInstallCalled = false;
      if (!autoUpdater.install(false, false)) failure ??= new Error('electron-updater did not install it');
    } finally {
      autoUpdater.off('error', onError);
      autoUpdater.off('appimage-filename-updated', onRenamed);
    }
    // When dpkg fails, electron-updater has apt repair what may be missing, and takes that for success.
    if (!failure && method === 'package' && fileIdentity(program) === before) {
      failure = new Error('the package manager left the old program in place');
    }
    if (failure) {
      console.error('[update] Not installed:', failure.message);
      throw new UpdateError(
        method === 'package'
          ? 'The update was not installed. Your computer may have refused it, or the password was not given.'
          : 'The new version could not be put in place of this one.'
      );
    }

    // A sort can have begun meanwhile, while the password was being typed: then the user is asked, as on
    // any quit, and may keep this version running until it is done.
    finish({ phase: 'installed' });
    await quit(() => relaunch(newAppImage));
  }

  /** Runs `work` as the current job, and turns whatever goes wrong into a message. The app carries on. */
  async function run(version, thenInstall, work) {
    const current = { cancellation: null };
    job = current;
    publish({ phase: 'starting', version, thenInstall, percent: null, transferred: 0, total: 0, error: null });
    try {
      await work(current);
    } catch (error) {
      if (!isCurrent(current)) return;
      console.error('[update] The update failed:', error);
      finish({ phase: 'failed', error: state.downloaded ? installFailure(error) : downloadFailure(error) });
    }
  }

  /**
   * Downloads `version`, as soon as no sort is running. With `thenInstall` the user has also agreed to
   * install it and restart when that is done; otherwise it waits for `installDownloaded`.
   */
  function start(version, thenInstall) {
    if (!method || !isVersion(version) || job || state.phase === 'installed') return;

    run(version, thenInstall, async (current) => {
      if (!(await sortIsDone(current))) return;
      publish({ phase: 'downloading' });
      await download(current, version);
      if (!isCurrent(current)) return;
      if (thenInstall) await install(current);
      else finish({ phase: 'ready' });
    });
  }

  /** Installs the downloaded update and restarts, as soon as no sort is running. */
  function installDownloaded() {
    if (!downloaded || job || state.phase === 'installed') return;
    run(downloaded.version, true, install);
  }

  /** Calls off what is waiting or downloading. An installation that has begun is left to finish. */
  function cancel() {
    if (!job || state.phase === 'installing') return;
    const { cancellation } = job;
    finish({ phase: state.downloaded ? 'ready' : 'idle' });
    cancellation?.cancel();
  }

  return { state: () => state, start, installDownloaded, cancel };
}

module.exports = { createUpdater, installMethod, isReleaseUrl, isVersion };

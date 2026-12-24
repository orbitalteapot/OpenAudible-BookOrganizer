import { unreachableMessage } from './mode';

/** The dev backend's fixed address, for a plain browser tab on the Vite dev server. */
const DEV_BACKEND_URL = 'http://127.0.0.1:5123';
const VITE_DEV_PORT = '5173';

/**
 * Where the backend is. The desktop app's backend listens on a port Electron picked, which the
 * preload script hands over; the Vite dev server has no backend of its own, so a browser tab on it
 * talks to one started by hand; anything else was served by the backend itself.
 *
 * Read on every request rather than once at import, so it never depends on module load order.
 */
function apiBase() {
  if (typeof window === 'undefined') return '';
  if (window.electronAPI?.backendUrl) return window.electronAPI.backendUrl;
  if (window.location.port === VITE_DEV_PORT) return DEV_BACKEND_URL;
  return '';
}

/**
 * A request the backend refused or could not answer. `code` and `field` come from the backend's
 * error body when it sends them: `code` says what went wrong ("destinationMissing",
 * "alreadyRunning"), `field` which setting it is about ("destinationPath"), so the page can show
 * the message next to that setting.
 */
export class ApiError extends Error {
  constructor(message, { status = 0, code = null, field = null } = {}) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.field = field;
  }
}

/**
 * Whether `error` is a request that got no answer at all: the organizer could not be reached, or did
 * not answer in time. Such an error says nothing about the settings or the folders, and nothing once
 * the organizer answers again; any other is its answer, true until something changes it.
 */
export function isUnanswered(error) {
  return error?.code === 'unreachable' || error?.code === 'timeout';
}

/** Whether an error with this `code` is one the app says above every page itself once it has lost contact. */
export function isSaidByApp(code) {
  return code === 'unreachable' || code === 'signInNeeded';
}

/**
 * Answers a proxy gives for a server behind it that is not answering: nginx, Traefik and the NAS
 * proxies in front of a container send these while it restarts.
 */
const GATEWAY_STATUSES = new Set([502, 503, 504]);

/**
 * The error a failed response describes. The backend answers with JSON, but a crashed or
 * not-yet-started backend answers with HTML or nothing at all, and letting res.json() throw there
 * would replace a useful message with a JSON parse error.
 *
 * An answer that is not the backend's own (a proxy's error page, a gateway status) means the
 * organizer is not answering, so it is the same error as a failed connection: the page then says
 * so in plain words, and clears it once the organizer answers again, instead of showing
 * "HTTP 502" until some later save happens to work.
 */
async function readError(res) {
  let body = null;

  try {
    body = JSON.parse(await res.text());
  } catch {
    // Not JSON, so not the backend's answer.
  }

  // The server wants its password and the browser has not sent it: the sign-in was dismissed, or the
  // password changed while the page was open. Only loading the page again makes the browser ask.
  if (res.status === 401) {
    return new ApiError('This organizer needs a password. Reload the page to sign in.', {
      status: 401,
      code: 'signInNeeded',
    });
  }

  if (body === null || GATEWAY_STATUSES.has(res.status)) {
    return new ApiError(unreachableMessage(), { status: res.status, code: 'unreachable' });
  }

  return new ApiError(body.error || `Request failed (HTTP ${res.status})`, {
    status: res.status,
    code: body.code ?? null,
    field: body.field ?? null,
  });
}

/**
 * How long any request may take before it is given up on. Reading the settings looks at every
 * folder, and on an offline network share (a hard NFS mount) that can hang for good; so can saving
 * them, starting a sort and reading the export, which look at the same folders. The settings hook
 * sends its requests one at a time, so one that never ends would hold up every save and refresh
 * behind it, with the controls waiting on it and nothing said.
 */
const REQUEST_TIMEOUT_MS = 60_000;

/**
 * The run's progress only reads the organizer's memory, and its health nothing at all, so they never need long. Polls that hang for
 * a minute each (a paused container, a dropped VPN) would take half an hour to add up to "lost contact".
 */
export const PROGRESS_TIMEOUT_MS = 5_000;

async function request(path, { method = 'GET', body, timeoutMs = REQUEST_TIMEOUT_MS } = {}) {
  const options = { method, signal: AbortSignal.timeout(timeoutMs) };
  // Everything but a GET is sent as JSON, with or without a body: the backend refuses anything else,
  // because a web site can only send JSON to it after a preflight the backend turns down.
  if (method !== 'GET') options.headers = { 'Content-Type': 'application/json' };
  if (body !== undefined) options.body = JSON.stringify(body);

  let res;
  try {
    res = await fetch(`${apiBase()}${path}`, options);
  } catch (err) {
    // Not the same as not answering at all: the organizer is there, but stuck on a folder. A change
    // may have been made all the same, which is for the caller to find out.
    if (err?.name === 'TimeoutError') {
      throw new ApiError(
        'The organizer did not answer in time. A network drive or disk that has stopped responding can cause this: check that it is connected.',
        { code: 'timeout' }
      );
    }
    throw new ApiError(unreachableMessage(), { code: 'unreachable' });
  }

  if (!res.ok) throw await readError(res);
  return res.status === 204 ? null : res.json();
}

export async function healthCheck() {
  try {
    await request('/api/health', { timeoutMs: PROGRESS_TIMEOUT_MS });
    return true;
  } catch {
    return false;
  }
}

/** The settings in force, with which of them the server fixes and whether each path can be found. */
export function getSettings() {
  return request('/api/settings');
}

/** Saves the fields in `patch` (wire names, e.g. `{ destinationPath }`) and returns the new settings. */
export function updateSettings(patch) {
  return request('/api/settings', { method: 'PUT', body: patch });
}

export function getSchedule() {
  return request('/api/schedule');
}

/**
 * Reads the library export named in the settings: `{ books, skippedRows, warnings, coverToken }`.
 * `coverToken` changes whenever the export is read again; see `coverUrl`.
 */
export function parseLibrary() {
  return request('/api/books/parse', { method: 'POST' });
}

/** The books the backend read last, without reading the export again. */
export function getBooks() {
  return request('/api/books');
}

/**
 * Which books have their audio in the source folder: `{ inSource: [bool…], count, coverToken }`, in the
 * order `parseLibrary` returned them with this `coverToken`. Another device may have had a changed export
 * read since, so the backend answers 404 when it can no longer tell which books those were.
 */
export function getBookFiles(coverToken) {
  return request(`/api/books/files?v=${encodeURIComponent(coverToken)}`);
}

/**
 * Where a book's picture is, for an <img>: `index` is the book's place in the list `parseLibrary`
 * returned. The backend answers 404 for a book without one. The token makes the address new when the
 * export is read again, so the browser never shows a picture it kept for another book in that place.
 */
export function coverUrl(index, coverToken) {
  return `${apiBase()}/api/books/cover?index=${index}&v=${encodeURIComponent(coverToken)}`;
}

/**
 * One folder on the server, for choosing paths in the browser:
 * `{ path, parent, entries: [{ name, path, kind: 'folder' | 'file' }], roots, truncated }`. Without a
 * `path` it starts in the home folder. `files: 'export'` also lists the files that could be a library export.
 *
 * A POST although it changes nothing: on Windows, only looking at \\server\share signs in to that server,
 * and a web site can have any browser send a GET.
 */
export function browseFolder({ path = '', files = 'none' } = {}) {
  return request('/api/browse', { method: 'POST', body: { path, files } });
}

/**
 * Starts a sort with the saved settings. `comparisonMode` overrides the saved update check for this
 * run only; `createDestination` is sent once the user has agreed to create a missing destination, and
 * `confirmUnmounted` once they have agreed to sort into one that has lost the file earlier sorts left.
 */
export function startSort({ comparisonMode, createDestination = false, confirmUnmounted = false } = {}) {
  return request('/api/sort/start', { method: 'POST', body: { comparisonMode, createDestination, confirmUnmounted } });
}

/** The current or most recent sort, however it was started. */
export function getRunStatus() {
  return request('/api/sort/progress', { timeoutMs: PROGRESS_TIMEOUT_MS });
}

export function cancelSort() {
  return request('/api/sort/cancel', { method: 'POST' });
}

/**
 * Works out what a sort with the saved settings would do, without touching a file. Answers with the
 * preview's status, which `getPreview` then follows; a preview already running is replaced.
 */
export function startPreview() {
  return request('/api/sort/preview', { method: 'POST', body: {} });
}

/**
 * The current or most recent preview: its progress while it runs, and once finished its `counts`,
 * `bytesToCopy`, `items` (`{ title, action, from, to, bytes, message }`), `problems`, and `isStale` when
 * the settings, the export or the library have changed since. Not as short a wait as the sort's
 * progress: a finished preview of a large library is a large answer.
 */
export function getPreview() {
  return request('/api/sort/preview');
}

export function cancelPreview() {
  return request('/api/sort/preview/cancel', { method: 'POST' });
}

/** Finished sorts, newest first: `{ runs: [{ id, startedUtc, finishedUtc, trigger, totalBooks, counts, … }] }`. */
export function getHistory() {
  return request('/api/history');
}

export function clearHistory() {
  return request('/api/history', { method: 'DELETE' });
}

/**
 * Whether there is a newer release: `{ currentVersion, latestVersion, updateAvailable, releaseUrl, notes,
 * publishedUtc, checkedUtc, enabled, edition: 'desktop' | 'server' | 'docker' | 'dev', howTo }`. What the
 * organizer found when it last looked, once a day; this does not make it look.
 */
export function getUpdate() {
  return request('/api/update');
}

/**
 * Makes the organizer look for a newer release now, which it does at most once a minute. Answers as
 * `getUpdate` does, with an `error` in words when GitHub did not.
 */
export function checkForUpdate() {
  return request('/api/update/check', { method: 'POST' });
}

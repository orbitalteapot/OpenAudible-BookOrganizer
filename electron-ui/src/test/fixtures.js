// Backend responses as the API sends them, for tests to adjust.

/** When to sort, as the settings hold it: always complete, with what modes not in use remember. */
export const scheduleSetting = (overrides = {}) => ({
  mode: 'off',
  intervalMinutes: 1440,
  time: '03:00',
  day: 'sunday',
  ...overrides,
});

export const settingsResponse = (overrides = {}) => ({
  csvPath: '/books/library.csv',
  sourcePath: '/books/source',
  destinationPath: '/books/sorted',
  folderLayout: 'bookNumber',
  comparisonMode: 'quick',
  copySpeed: 'normal',
  booksAtOnce: 2,
  copyCovers: false,
  writeDetails: false,
  schedule: scheduleSetting(),
  keepRunningInBackground: false,
  openAtLogin: false,
  checkForUpdates: true,
  locks: { paths: false, schedule: false },
  pathStatus: { csv: 'ok', source: 'ok', destination: 'ok' },
  pathMessages: { csv: null, source: null, destination: null },
  serverWarnings: [],
  // Off here, though the paths are not locked: pass `canBrowse: true` for the browser's folder picker.
  canBrowse: false,
  version: '4.0.0',
  ...overrides,
});

export const counts = (overrides = {}) => ({
  new: 0,
  updated: 0,
  moved: 0,
  upToDate: 0,
  notFound: 0,
  failed: 0,
  ...overrides,
});

export const idleStatus = () => ({
  state: 'idle',
  trigger: null,
  startedUtc: null,
  finishedUtc: null,
  totalBooks: 0,
  currentBook: 0,
  percentage: 0,
  currentTitle: null,
  counts: counts(),
  problems: [],
  problemCount: 0,
  isCanceled: false,
  preparing: false,
  error: null,
  errorCode: null,
  errorField: null,
});

export const runningStatus = (overrides = {}) => ({
  ...idleStatus(),
  state: 'running',
  trigger: 'manual',
  startedUtc: new Date().toISOString(),
  totalBooks: 100,
  currentBook: 42,
  percentage: 42,
  currentTitle: 'We Are Legion (We Are Bob) — Dennis E. Taylor',
  counts: counts({ new: 2, upToDate: 40 }),
  ...overrides,
});

export const scheduleResponse = (overrides = {}) => ({
  ...scheduleSetting(),
  locked: false,
  nextRunUtc: null,
  lastRun: null,
  retrying: false,
  blockedReason: null,
  // The browser's own, so that a test runs the same wherever it does.
  timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
  watch: null,
  ...overrides,
});

/** A library as the backend sends it, with a token so that covers have addresses. */
export const libraryResponse = (books = [], overrides = {}) => ({
  books,
  skippedRows: 0,
  warnings: [],
  coverToken: 'token-1',
  ...overrides,
});

/** Which books of a `libraryResponse` are downloaded. */
export const filesResponse = (inSource = [], overrides = {}) => ({
  inSource,
  count: inSource.length,
  coverToken: 'token-1',
  ...overrides,
});

export const idlePreview = () => ({
  state: 'idle',
  startedUtc: null,
  finishedUtc: null,
  currentBook: 0,
  totalBooks: 0,
  percentage: 0,
  preparing: false,
  isCanceled: false,
  error: null,
  errorCode: null,
  errorField: null,
  counts: counts(),
  bytesToCopy: 0,
  freeBytes: null,
  items: [],
  problems: [],
  problemCount: 0,
  isStale: false,
});

export const finishedPreview = (overrides = {}) => ({
  ...idlePreview(),
  state: 'finished',
  startedUtc: new Date().toISOString(),
  finishedUtc: new Date().toISOString(),
  currentBook: 2,
  totalBooks: 2,
  percentage: 100,
  counts: counts({ new: 1, moved: 1 }),
  bytesToCopy: 410_000_000,
  items: [
    {
      title: 'We Are Legion (We Are Bob)',
      action: 'new',
      from: null,
      to: 'Dennis E. Taylor/Bobiverse/Book 1',
      bytes: 410_000_000,
      message: null,
    },
    {
      title: 'For We Are Many',
      action: 'moved',
      from: 'Dennis E. Taylor/For We Are Many',
      to: 'Dennis E. Taylor/Bobiverse/Book 2',
      bytes: 0,
      message: null,
    },
  ],
  ...overrides,
});

export const historyRun = (overrides = {}) => ({
  id: 'run-1',
  startedUtc: new Date().toISOString(),
  finishedUtc: new Date().toISOString(),
  trigger: 'manual',
  totalBooks: 5,
  counts: counts({ new: 1, upToDate: 4 }),
  problemCount: 0,
  problems: [],
  isCanceled: false,
  error: null,
  errorCode: null,
  repeats: 0,
  ...overrides,
});

/** The newest release is the one that is running; see `availableUpdate`. */
export const updateResponse = (overrides = {}) => ({
  currentVersion: '4.0.0',
  latestVersion: '4.0.0',
  updateAvailable: false,
  releaseUrl: 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/4.0.0',
  notes: '',
  publishedUtc: '2026-01-10T12:00:00Z',
  checkedUtc: new Date().toISOString(),
  enabled: true,
  edition: 'docker',
  howTo: 'docker compose pull && docker compose up -d',
  ...overrides,
});

export const availableUpdate = (overrides = {}) =>
  updateResponse({
    latestVersion: '4.1.0',
    updateAvailable: true,
    releaseUrl: 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/4.1.0',
    notes: "What's new\n\n• Covers are copied too\n• Faster previews",
    ...overrides,
  });

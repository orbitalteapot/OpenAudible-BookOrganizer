/**
 * The three paths a sort needs, as the settings name them (`field`), as `pathStatus` names them
 * (`status`), and as the server's environment names them (`variable`) — whoever runs the server can set them there.
 * `noun` is the name inside a sentence; `description` says what the path is for, for someone setting
 * it up for the first time, and that the source is only ever read.
 */
export const PATH_FIELDS = [
  {
    field: 'csvPath',
    status: 'csv',
    variable: 'CSV_PATH',
    label: 'OpenAudible export',
    noun: 'library export',
    kind: 'file',
    description: 'Made in OpenAudible with File > Export Book List.',
  },
  {
    field: 'sourcePath',
    status: 'source',
    variable: 'SOURCE_PATH',
    label: 'Source folder',
    noun: 'source folder',
    kind: 'folder',
    description: 'Where OpenAudible keeps your downloaded books. Files here are only read, never changed.',
  },
  {
    field: 'destinationPath',
    status: 'destination',
    variable: 'DESTINATION_PATH',
    label: 'Destination folder',
    noun: 'destination folder',
    kind: 'folder',
    description: 'A separate folder where the organized copy is kept, such as your Audiobookshelf library.',
  },
];

export const CSV_FIELD = PATH_FIELDS[0];

/**
 * Why no path can be picked while a sort runs: the run goes on with the ones it started with, and
 * the page would show new paths beside a sort of the old ones.
 */
export const RUN_ACTIVE_PATH_REASON = "Folders can't be changed while a sort is running.";

const NOT_THERE_YET =
  'Folder not found. If it is new, the first sort creates it. If not, check that its drive is connected.';

/**
 * One path's status, as `{ tone, text }`: the last error the backend gave for it, otherwise what the
 * backend sees there now. The one wording for this, used by the Folders card and by the Library, where
 * the app opens. A path the server's environment sets can only be changed there, so the
 * backend words what is wrong with it (`pathMessages`), as it does for a refused start and the
 * Automatic sorting card; it can tell a missing subfolder from a missing mount, which this cannot.
 */
export function describePath({ field, status, kind, variable }, settings, error, isElectron) {
  if (error) return { tone: 'critical', text: error };
  // Where paths are chosen here, a destination that is not there may be one that was just named, and a
  // sort can start: it asks first, in case a drive is missing. With automatic sorting on it was there
  // when it was chosen.
  const mayBeNew = field === 'destinationPath' && !settings?.locks?.paths && settings?.schedule?.mode === 'off';

  switch (settings?.pathStatus?.[status]) {
    case 'ok':
      return { tone: 'positive', text: 'Found' };
    case 'empty':
      return { tone: 'caution', text: 'This folder is empty. Is the drive connected?' };
    case 'notFound':
      if (mayBeNew) return { tone: 'caution', text: NOT_THERE_YET };
      return {
        tone: 'critical',
        text: settings.pathMessages?.[status] ?? `${kind === 'file' ? 'File' : 'Folder'} not found`,
      };
    case 'notReadable':
      return {
        tone: 'critical',
        text: settings.pathMessages?.[status] ?? `The organizer has no permission to open this ${kind}`,
      };
    case 'notWritable':
      return { tone: 'critical', text: "Can't write to this folder" };
    case 'unmounted':
      return {
        tone: 'critical',
        text: settings.pathMessages?.[status] ?? 'The file earlier sorts left here is gone. Is the drive connected?',
      };
    default:
      return { tone: 'neutral', text: isElectron || canChoosePaths(settings) ? 'Not set' : `Not set — set ${variable} on the server` };
  }
}

/**
 * Whether the backend can look for books in the source folder. While it cannot, none is known to be missing.
 * An empty folder is what a drive that is not mounted leaves in its place, so that counts as not seeing it.
 */
export function canSeeSource(settings) {
  return !['notFound', 'notReadable', 'empty'].includes(settings?.pathStatus?.source);
}

/**
 * Whether paths can be chosen on the page: with the system's own pickers in the desktop app, and through
 * the server's folders in a browser when the server allows it. Never when the server sets them.
 */
export function canChoosePaths(settings, isElectron) {
  return !settings?.locks?.paths && Boolean(isElectron || settings?.canBrowse);
}

/** Error codes that say a path is not there or closed to the organizer, which the backend finding it later answers. */
const NOT_THERE_CODES = new Set(['notSet', 'notFound', 'notReadable', 'destinationMissing', 'csvNotFound']);

/**
 * Whether an error about a path (`{ field, code }`, as the backend sent it) is moot because the
 * backend now finds that path: a drive was plugged in, a volume mounted. The one rule for every
 * path error, however it came about (a refused save, a refused start). Only errors that said the path
 * could not be seen: "can't write" or "inside the source" are not answered by the folder being found.
 */
export function isFoundAgain({ field, code }, pathStatus) {
  const path = PATH_FIELDS.find((candidate) => candidate.field === field);
  return Boolean(path) && NOT_THERE_CODES.has(code) && ['ok', 'empty'].includes(pathStatus?.[path.status]);
}

/** "a", "a and b", "a, b and c". */
function listOf(items) {
  return items.length < 2 ? items.join('') : `${items.slice(0, -1).join(', ')} and ${items[items.length - 1]}`;
}

/**
 * Why a sort cannot start with these settings because a path is missing, or null when all three
 * are set. The one check behind Start sorting and turning on automatic sorting. Whether the paths
 * work is the backend's to say when asked; this only catches what can be seen without asking.
 */
export function pathsBlockedReason(settings, isElectron) {
  const missing = PATH_FIELDS.filter(({ field }) => !settings?.[field]);
  if (missing.length === 0) return null;

  return canChoosePaths(settings, isElectron)
    ? `Choose the ${listOf(missing.map(({ noun }) => noun))} first.`
    : `Set ${listOf(missing.map(({ variable }) => variable))} on the server.`;
}

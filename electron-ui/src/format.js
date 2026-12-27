import { isDesktop } from './mode';

// OpenAudible writes a book's length in one of two shapes depending on version and export
// settings: a clock value, "18:22:00", or prose, "12 hrs and 34 mins". Both are understood, and
// anything else is passed through untouched rather than being dropped.
const CLOCK_PATTERN = /^(\d+):([0-5]?\d)(?::([0-5]?\d))?$/;
const PROSE_PATTERN = /(?:(\d+)\s*h(?:ou)?rs?)?\D*(?:(\d+)\s*min(?:ute)?s?)?/i;

/**
 * Total length in minutes, or null when the value is not a duration we recognise.
 *
 * Sorting needs this rather than the text. Comparing "45 mins" against "9 hrs and 9 mins" as
 * strings — even with numeric collation — reads 45 against 9 and files three quarters of an hour
 * after nine hours. Clock values are worse: nothing in "18:22:00" tells a string comparison which
 * part is hours, and treating them as unparseable would sink every book in a real library to the
 * bottom of the column.
 */
export function durationMinutes(raw) {
  if (raw === null || raw === undefined) return null;

  const text = String(raw).trim();
  if (!text) return null;

  // "18:22:00" (h:mm:ss) or "18:22" (h:mm). Seconds are dropped rather than rounded, so the
  // displayed value never disagrees with the number the column is ordered by.
  const clock = CLOCK_PATTERN.exec(text);
  if (clock) {
    return Number(clock[1]) * 60 + Number(clock[2]);
  }

  const prose = PROSE_PATTERN.exec(text);
  if (!prose) return null;

  const hours = Number(prose[1] || 0);
  const minutes = Number(prose[2] || 0);
  if (!hours && !minutes) return null;

  return hours * 60 + minutes;
}

/**
 * At column width the source text truncates to "12 hrs and…", and a clock value gives no sense of
 * scale at a glance, so both are rewritten compactly. Anything unrecognised is shown as-is.
 */
export function formatDuration(raw) {
  if (raw === null || raw === undefined || String(raw).trim() === '') return '—';

  const text = String(raw).trim();
  const total = durationMinutes(text);
  if (total === null) return text;

  const hours = Math.floor(total / 60);
  const minutes = total % 60;

  if (!hours && !minutes) return '—';
  if (!hours) return `${minutes}m`;
  if (!minutes) return `${hours}h`;

  return `${hours}h ${minutes}m`;
}

const BYTE_UNITS = ['bytes', 'KB', 'MB', 'GB', 'TB'];

/** "410 MB", "4.2 GB": a file size in thousands, as most systems and every disk's box count them. */
export function formatBytes(bytes) {
  let value = bytes || 0;
  let unit = 0;
  // From 999.5 on, a rounded value would read "1,000 MB".
  while (value >= 999.5 && unit < BYTE_UNITS.length - 1) {
    value /= 1000;
    unit++;
  }
  const digits = unit > 0 && value < 9.95 ? 1 : 0;
  return `${value.toLocaleString(undefined, { maximumFractionDigits: digits })} ${BYTE_UNITS[unit]}`;
}

/** The units an interval is given in, the largest first, with how many minutes each is. */
export const INTERVAL_UNITS = [
  { value: 'day', label: 'days', minutes: 1440 },
  { value: 'hour', label: 'hours', minutes: 60 },
  { value: 'minute', label: 'minutes', minutes: 1 },
];

/** An interval in the largest unit that divides it: 360 is `{ amount: 6, unit: 'hour' }`. */
export function splitInterval(minutes) {
  const unit = INTERVAL_UNITS.find((candidate) => minutes % candidate.minutes === 0);
  return { amount: minutes / unit.minutes, unit: unit.value };
}

/** "Every 6 hours", "Every day", "Every 45 minutes" — for a schedule interval in minutes. */
export function formatInterval(minutes) {
  const { amount, unit } = splitInterval(minutes);
  return amount === 1 ? `Every ${unit}` : `Every ${amount.toLocaleString()} ${unit}s`;
}

/** "6 hours", "an hour", "a day": how long an interval is. */
function intervalLength(minutes) {
  const { amount, unit } = splitInterval(minutes);
  if (amount === 1) return unit === 'hour' ? 'an hour' : `a ${unit}`;
  return `${amount.toLocaleString()} ${unit}s`;
}

const TIME_FORMAT = new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: '2-digit' });
const DATE_FORMAT = new Intl.DateTimeFormat(undefined, { weekday: 'short', day: 'numeric', month: 'short' });
const RELATIVE_FORMAT = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' });
const DAY_MS = 86_400_000;

/** Whole calendar days from `now` to `date` in local time: 0 today, -1 yesterday, 1 tomorrow. */
function calendarDaysBetween(now, date) {
  const midnight = (value) => new Date(value.getFullYear(), value.getMonth(), value.getDate()).getTime();
  return Math.round((midnight(date) - midnight(now)) / DAY_MS);
}

/** "today at 21:14", "yesterday at 21:14", "Mon 3 Oct at 21:14", in the user's locale. */
export function formatDateTime(value, now = new Date()) {
  const date = new Date(value);
  const time = TIME_FORMAT.format(date);

  switch (calendarDaysBetween(now, date)) {
    case 0:
      return `today at ${time}`;
    case -1:
      return `yesterday at ${time}`;
    case 1:
      return `tomorrow at ${time}`;
    default:
      return `${DATE_FORMAT.format(date)} at ${time}`;
  }
}

const LONG_DATE = { weekday: 'long', day: 'numeric', month: 'long' };
const DAY_FORMAT = new Intl.DateTimeFormat(undefined, LONG_DATE);
const DAY_YEAR_FORMAT = new Intl.DateTimeFormat(undefined, { ...LONG_DATE, year: 'numeric' });

/** "Today", "Yesterday", "Monday, October 3", and with the year when it is not this one: a heading for a day. */
export function formatDay(value, now = new Date()) {
  const date = new Date(value);

  switch (calendarDaysBetween(now, date)) {
    case 0:
      return 'Today';
    case -1:
      return 'Yesterday';
    default:
      return (date.getFullYear() === now.getFullYear() ? DAY_FORMAT : DAY_YEAR_FORMAT).format(date);
  }
}

/** "21:14", in the user's locale. */
export function formatTime(value) {
  return TIME_FORMAT.format(new Date(value));
}

/** How long something took: "less than a minute", "12 min", "1 h 5 min". */
export function formatElapsed(from, to) {
  const minutes = Math.round((new Date(to).getTime() - new Date(from).getTime()) / 60_000);
  if (!(minutes >= 1)) return 'less than a minute';
  if (minutes < 60) return `${minutes} min`;
  const rest = minutes % 60;
  return `${Math.floor(minutes / 60)} h${rest ? ` ${rest} min` : ''}`;
}

/** "in 3 hours", "5 minutes ago", "now" — how far `value` is from `now`, to the nearest unit. */
export function formatRelative(value, now = new Date()) {
  const minutes = Math.round((new Date(value).getTime() - now.getTime()) / 60_000);
  if (minutes === 0) return RELATIVE_FORMAT.format(0, 'second');
  if (Math.abs(minutes) < 60) return RELATIVE_FORMAT.format(minutes, 'minute');

  // Hours up to two days: a single day would read "tomorrow", which says less than "in 24 hours"
  // and repeats what formatDateTime already said beside it.
  const hours = Math.round(minutes / 60);
  if (Math.abs(hours) < 48) return RELATIVE_FORMAT.format(hours, 'hour');

  return RELATIVE_FORMAT.format(Math.round(hours / 24), 'day');
}

/** "a minute ago", "just now": how long ago the source folder was last looked at. */
function formatChecked(value, now) {
  const seconds = (now.getTime() - new Date(value).getTime()) / 1000;
  if (seconds < 45) return 'just now';
  return seconds < 90 ? 'a minute ago' : formatRelative(value, now);
}

/** The days a weekly sort can be on, by their names on the wire. */
export const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'].map((label) => ({
  value: label.toLowerCase(),
  label,
}));

/** "03:00" as the user's locale writes it, "03:00 AM" say. */
export function formatClock(time) {
  const [hours, minutes] = time.split(':').map(Number);
  // Any day without a clock change in it will do.
  return TIME_FORMAT.format(new Date(2001, 0, 1, hours, minutes));
}

/**
 * The server's date and time at `value`, as a Date whose local fields hold it, or null when this browser's
 * clock says the same. Null too for a zone this browser does not know: its own time is then the best there is.
 *
 * A time of day in the schedule is the server's, which in a container is often UTC whatever the reader's
 * own clock says.
 */
function onServerClock(value, timeZone) {
  if (!timeZone) return null;
  const date = new Date(value);
  let parts;
  try {
    parts = new Intl.DateTimeFormat('en-US', {
      timeZone,
      hourCycle: 'h23',
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
    }).formatToParts(date);
  } catch {
    return null;
  }
  const { year, month, day, hour, minute } = Object.fromEntries(parts.map((part) => [part.type, Number(part.value)]));
  const isSame =
    year === date.getFullYear() &&
    month === date.getMonth() + 1 &&
    day === date.getDate() &&
    hour === date.getHours() &&
    minute === date.getMinutes();
  return isSame ? null : new Date(year, month - 1, day, hour, minute);
}

/** What the server's clock says now, "14:05", or null when it says the same as this one. */
export function formatServerTime(timeZone, now = new Date()) {
  const there = onServerClock(now, timeZone);
  return there && formatTime(there);
}

/** "today at 21:14", "tomorrow at 03:00", "on Sunday at 03:00", and with the date from a week on. */
function formatUpcoming(date, now) {
  const days = calendarDaysBetween(now, date);
  if (days <= 1) return formatDateTime(date, now);
  return days < 7 ? `on ${WEEKDAYS[date.getDay()].label} at ${TIME_FORMAT.format(date)}` : `on ${formatDateTime(date, now)}`;
}

/** When automatic sorts happen, in words: "Every day at 03:00". Takes the schedule as the settings hold it. */
export function describeSchedule({ mode, intervalMinutes, time, day }) {
  switch (mode) {
    case 'changes':
      return 'When new books arrive';
    case 'interval':
      return formatInterval(intervalMinutes);
    case 'daily':
      return `Every day at ${formatClock(time)}`;
    case 'weekly':
      return `Every ${WEEKDAYS.find(({ value }) => value === day)?.label} at ${formatClock(time)}`;
    default:
      return 'Only when you press Start sorting';
  }
}

/** What is said in place of a next sort while one runs, which moves or uses up the next one. */
function describeDuringRun({ mode, intervalMinutes }, run, isDue) {
  if (run.trigger === 'scheduled') {
    return mode === 'changes' ? 'New books arrived. They are being sorted now.' : 'The scheduled sort is running now.';
  }
  if (mode === 'changes') return 'A sort is running now. After it, the next one waits for new books.';
  if (isDue) return 'A sort is already running. It counts as the one that is due now.';
  if (mode === 'interval') {
    return `A sort is running now. The next one follows ${intervalLength(intervalMinutes)} later.`;
  }
  return null;
}

/**
 * Where automatic sorting stands, in one sentence: `{ state, text, detail }`. `detail` is what else there
 * is to know when something is in the way, or null.
 *
 * `chosen` is the schedule in the settings and `status` what the backend last said about it. The settings
 * change with a save's own reply and the status is asked for after it, so until the two agree only what was
 * chosen is said: the status is still about the choice before.
 *
 * `state` is off | running | next | waiting | settling | unavailable | retrying | blocked.
 */
export function summariseSchedule(chosen, status, run, now = new Date()) {
  const say = (state, text, detail = null) => ({ state, text, detail });
  const { mode } = chosen;
  const running = run?.state === 'running';

  if (mode === 'off') {
    return running
      ? say('running', 'A sort is running now. After it, nothing is sorted until you press Start sorting.')
      : say('off', 'Nothing is sorted until you press Start sorting.');
  }

  const isCurrent = ['mode', 'intervalMinutes', 'time', 'day'].every((key) => status?.[key] === chosen[key]);
  const next = isCurrent && status.nextRunUtc ? new Date(status.nextRunUtc) : null;
  const isDue = next !== null && next <= now;

  const duringRun = running && describeDuringRun(chosen, run, isDue);
  if (duringRun) return say('running', duringRun);

  if (!isCurrent) {
    return mode === 'changes'
      ? say('waiting', 'Waiting for new books.')
      : say('next', `${describeSchedule(chosen)}.`);
  }

  // The time of day is the server's; every other time is the reader's own.
  const nextThere = mode === 'daily' || mode === 'weekly' ? next && onServerClock(next, status.timeZone) : null;
  const when = nextThere
    ? `${formatUpcoming(nextThere, onServerClock(now, status.timeZone) ?? now)}, server time`
    : next && formatUpcoming(next, now);
  const { watch, lastRun, retrying, blockedReason } = status;

  if (blockedReason) {
    const again = !when || isDue ? null : `${retrying ? 'Trying again' : 'The next try is'} ${when}.`;
    return say('blocked', `Automatic sorting can't run: ${blockedReason}`, again);
  }
  if (retrying) {
    const text = isDue ? 'Retrying now.' : when ? `Retrying ${when}.` : 'Retrying in a few minutes.';
    // A run without an error either could not sort some of the books, or was one started by hand that the
    // schedule waited for and someone canceled.
    const failed = lastRun && !lastRun.error && !lastRun.isCanceled ? countOf(lastRun.counts, 'failed') : 0;
    const reason = failed > 0 ? `${pluralBooks(failed)} could not be sorted. History says why.` : lastRun && summariseRun(lastRun).headline;
    return say('retrying', text, reason);
  }
  if (mode === 'changes') {
    if (watch?.state === 'unavailable') {
      return say(
        'unavailable',
        `Can't look for new books: ${watch.message ?? 'The library export or the source folder cannot be read.'}`,
        'Checking again every minute.'
      );
    }
    if (watch?.state === 'settling') {
      // The message names a file that holds the rest up, if one does.
      return say('settling', 'New files found. Sorting when they have finished downloading.', watch.message ?? null);
    }
    const checked = watch?.lastCheckedUtc ? ` Checked ${formatChecked(watch.lastCheckedUtc, now)}.` : '';
    return say('waiting', `Waiting for new books.${checked}`, watch?.message ?? null);
  }
  if (!when) return say('next', `${describeSchedule(chosen)}.`);
  if (isDue) return say('next', 'The next sort is due and starts in a moment.');
  const howLong = mode === 'interval' ? ` (${formatRelative(next, now)})` : '';
  return say('next', `Next sort ${when}${howLong}.`);
}

/**
 * The six things that can happen to a book in a sort, in the order they are shown and read out.
 * Every book lands in exactly one, so they add up to the books processed.
 */
export const RUN_COUNTS = [
  { key: 'new', label: 'New' },
  { key: 'updated', label: 'Updated' },
  { key: 'moved', label: 'Moved' },
  { key: 'upToDate', label: 'Up to date' },
  { key: 'notFound', label: 'Not found' },
  { key: 'failed', label: 'Failed' },
];

/** "1 book", "1,204 books". */
export function pluralBooks(count) {
  return `${count.toLocaleString()} book${count === 1 ? '' : 's'}`;
}

function countOf(counts, key) {
  return counts?.[key] || 0;
}

/** "3 new, 120 up to date" — only the outcomes that happened. */
function describeCounts(counts) {
  return RUN_COUNTS.filter(({ key }) => countOf(counts, key) > 0)
    .map(({ key, label }) => `${countOf(counts, key).toLocaleString()} ${label.toLowerCase()}`)
    .join(', ');
}

function booksProcessed(counts) {
  return RUN_COUNTS.reduce((sum, { key }) => sum + countOf(counts, key), 0);
}

/**
 * Not one book of the export was in the source folder. Undownloaded books do not explain that; a
 * source folder that is the wrong one (or, in a container, not mapped) does.
 */
function noneFound(counts) {
  const processed = booksProcessed(counts);
  return processed > 0 && countOf(counts, 'notFound') === processed;
}

/** Where to look when no book was found, in terms of where the source folder is set. */
function sourceFolderAdvice() {
  return isDesktop()
    ? 'Check that the source folder is the one OpenAudible downloads your books into.'
    : 'Check that the source folder is the one OpenAudible downloads your books into. In Docker, also check that it is mapped into the container.';
}

/** What the user may want to act on or be told about, whichever way the run ended. */
function outcomeNotes(counts, problems) {
  const aboutLibrary = (problems ?? []).filter((problem) => problem.isAboutLibrary).map((problem) => problem.message);
  const moved = countOf(counts, 'moved');
  const notFound = countOf(counts, 'notFound');
  const failed = countOf(counts, 'failed');

  return [
    ...aboutLibrary,
    // Every cause lands in the same count (see SortPlanner): another folder layout, a book whose details have
    // changed, and files an older version left loose or in a "Book N" folder two books shared. The note names
    // them all rather than blaming one the user may know nothing about.
    moved > 0 &&
      `${pluralBooks(moved)} already in the destination folder ${moved === 1 ? 'was' : 'were'} moved to where ${moved === 1 ? 'it now belongs' : 'they now belong'}: the folder layout or ${moved === 1 ? 'its' : 'their'} author, series, number or title changed, or an older version left ${moved === 1 ? 'it' : 'them'} loose or sharing a Book N folder.`,
    notFound > 0 &&
      (noneFound(counts)
        ? `None of the books in the export were found in the source folder. ${sourceFolderAdvice()}`
        : `${pluralBooks(notFound)} in the export ${notFound === 1 ? 'has' : 'have'} no file in the source folder. These are usually books that have not been downloaded yet.`),
    failed > 0 &&
      (aboutLibrary.length > 0
        ? 'The problems list names every book that could not be copied.'
        : `${pluralBooks(failed)} could not be copied. The problems list says why.`),
  ].filter(Boolean);
}

/**
 * How a finished run went, in words: `{ headline, details, tone }`. The one description of a run,
 * used by the Progress card, the screen-reader announcement and the schedule's "Last sort" line,
 * so a run reads the same wherever it is mentioned. Takes a run status or a schedule's last-run
 * record; both carry the same counts, problemCount, isCanceled and error.
 *
 * `tone` is one of the banner tones: positive, caution or critical. Books without a file do not change it,
 * since most libraries always have some that were never downloaded: a warning after every sort is no
 * warning. The details still mention them.
 */
export function summariseRun(run) {
  const counts = run?.counts;
  const processed = booksProcessed(counts);
  const notes = outcomeNotes(counts, run?.problems);
  const soFar = processed > 0 ? [`Before it stopped: ${describeCounts(counts)}.`] : [];

  if (run?.isCanceled) {
    return {
      // The backend gives a reason only when the user did not cancel ("Canceled because the app closed.").
      headline: run.error || `Sort canceled after ${pluralBooks(processed)}.`,
      details: [...soFar, ...notes, 'Books already copied are complete. The next sort picks up where this one stopped.'],
      tone: 'caution',
    };
  }

  if (run?.error) {
    return { headline: `Sort failed: ${run.error}`, details: [...soFar, ...notes], tone: 'critical' };
  }

  const hasWarnings = run?.problemCount > countOf(counts, 'notFound');
  const hasFailures = countOf(counts, 'failed') > 0;
  const tone = hasFailures || noneFound(counts) ? 'critical' : hasWarnings ? 'caution' : 'positive';
  const headline = noneFound(counts)
    ? `Sort complete, but no book was found in the source folder (${pluralBooks(processed)} in the export).`
    : processed > 0
      ? `${hasFailures ? 'Sort finished with problems' : 'Sort complete'}: ${describeCounts(counts)}.`
      : 'Sort complete: the export lists no books.';

  return { headline, details: notes, tone };
}

/** What a sort changes, as opposed to what it leaves as it is. */
export const CHANGE_KEYS = ['new', 'updated', 'moved'];

/**
 * What a finished preview found, in words: `{ headline, details, changes }`. `headline` is the one line
 * used wherever the preview is mentioned ("12 new · 3 moved · 4.2 GB to copy"), `details` what else there
 * is to say about the rest of the books, and `changes` how many a sort would do something with.
 */
export function summarisePreview(preview) {
  const counts = preview?.counts;
  const changes = CHANGE_KEYS.reduce((sum, key) => sum + countOf(counts, key), 0);
  const [upToDate, notFound, failed] = ['upToDate', 'notFound', 'failed'].map((key) => countOf(counts, key));

  const details = [
    upToDate > 0 && `${pluralBooks(upToDate)} ${upToDate === 1 ? 'is' : 'are'} already up to date.`,
    notFound > 0 &&
      (noneFound(counts)
        ? sourceFolderAdvice()
        : `${pluralBooks(notFound)} ${notFound === 1 ? 'has' : 'have'} no file in the source folder, usually because ${notFound === 1 ? 'it has' : 'they have'} not been downloaded yet.`),
    failed > 0 && `${pluralBooks(failed)} could not be sorted. The list says why.`,
  ].filter(Boolean);

  if (booksProcessed(counts) === 0) return { headline: 'The export lists no books.', details, changes };
  if (noneFound(counts)) return { headline: 'No book was found in the source folder.', details, changes };
  if (changes === 0) return { headline: 'Nothing would change.', details, changes };

  const parts = RUN_COUNTS.filter(({ key }) => CHANGE_KEYS.includes(key) && countOf(counts, key) > 0).map(
    ({ key, label }) => `${countOf(counts, key).toLocaleString()} ${label.toLowerCase()}`
  );
  if (preview.bytesToCopy > 0) parts.push(`${formatBytes(preview.bytesToCopy)} to copy`);
  return { headline: parts.join(' · '), details, changes };
}

/** Why a sort may run out of room, going by a finished preview, or null when there is enough or that is not known. */
export function describeRoom(preview) {
  const { bytesToCopy = 0, freeBytes = null } = preview ?? {};
  if (freeBytes === null || bytesToCopy <= freeBytes) return null;
  return `There may not be enough room: ${formatBytes(bytesToCopy)} to copy, ${formatBytes(freeBytes)} free on the disk with your library.`;
}

/** The version without the commit a build adds to it: "4.0.0+3f2a1c" is of no use to anyone reading it. */
export function shortVersion(version) {
  return version.split('+')[0];
}

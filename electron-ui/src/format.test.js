import { describe, expect, it } from 'vitest';
import { counts as noCounts, scheduleResponse, scheduleSetting } from './test/fixtures';
import {
  describeRoom,
  describeSchedule,
  formatBytes,
  formatClock,
  formatDateTime,
  formatDay,
  formatElapsed,
  formatInterval,
  formatRelative,
  formatServerTime,
  formatTime,
  splitInterval,
  summarisePreview,
  summariseRun,
  summariseSchedule,
} from './format';

describe('formatInterval', () => {
  it.each([
    [60, 'Every hour'],
    [360, 'Every 6 hours'],
    [1440, 'Every day'],
    [10080, 'Every 7 days'],
    [45, 'Every 45 minutes'],
  ])('describes %s minutes as "%s"', (minutes, expected) => {
    expect(formatInterval(minutes)).toBe(expected);
  });
});

const counts = (overrides = {}) => ({ new: 0, updated: 0, moved: 0, upToDate: 0, notFound: 0, failed: 0, ...overrides });

describe('summariseRun', () => {
  it('lists only what happened, in the tile order', () => {
    const summary = summariseRun({ counts: counts({ upToDate: 120, new: 3 }), problemCount: 0 });

    expect(summary.headline).toBe('Sort complete: 3 new, 120 up to date.');
    expect(summary.details).toEqual([]);
    expect(summary.tone).toBe('positive');
  });

  it('explains moved and missing books, without a warning about either', () => {
    const summary = summariseRun({ counts: counts({ moved: 2, notFound: 1, upToDate: 5 }), problemCount: 1 });

    expect(summary.headline).toBe('Sort complete: 2 moved, 5 up to date, 1 not found.');
    expect(summary.details).toEqual([
      '2 books already in the destination folder were moved to where they now belong: the folder layout or their author, series, number or title changed, or an older version left them loose or sharing a Book N folder.',
      '1 book in the export has no file in the source folder. These are usually books that have not been downloaded yet.',
    ]);
    // Most libraries always have some, so a warning about them would be there after every sort.
    expect(summary.tone).toBe('positive');
  });

  it('warns when there is more to know than which books were not found', () => {
    expect(summariseRun({ counts: counts({ new: 2, notFound: 3 }), problemCount: 4 }).tone).toBe('caution');
  });

  it('treats a failed book as critical', () => {
    const summary = summariseRun({ counts: counts({ failed: 1, new: 4 }), problemCount: 1 });

    expect(summary.tone).toBe('critical');
    expect(summary.headline).toBe('Sort finished with problems: 4 new, 1 failed.');
    expect(summary.details).toContain('1 book could not be copied. The problems list says why.');
  });

  it('says first what is wrong with the whole library', () => {
    const problems = [{ kind: 'warning', message: 'The disk is full, so 1 book was not copied.', isAboutLibrary: true }, { kind: 'failed', message: 'No room.' }];

    expect(summariseRun({ counts: counts({ failed: 1, new: 4 }), problemCount: 2, problems }).details).toEqual([
      'The disk is full, so 1 book was not copied.',
      'The problems list names every book that could not be copied.',
    ]);
  });

  it('says how far a canceled run got', () => {
    const summary = summariseRun({ counts: counts({ new: 1, upToDate: 2 }), isCanceled: true });

    expect(summary.headline).toBe('Sort canceled after 3 books.');
    expect(summary.details[0]).toBe('Before it stopped: 1 new, 2 up to date.');
    expect(summary.tone).toBe('caution');
  });

  it('uses the reason the backend gave for a cancel nobody asked for', () => {
    const summary = summariseRun({ counts: counts(), isCanceled: true, error: 'Canceled because the app closed.' });

    expect(summary.headline).toBe('Canceled because the app closed.');
  });

  it('reports a failure with its reason', () => {
    const summary = summariseRun({
      counts: counts(),
      error: 'The destination folder does not exist. Is the drive connected?',
      errorCode: 'destinationMissing',
    });

    expect(summary.headline).toBe('Sort failed: The destination folder does not exist. Is the drive connected?');
    expect(summary.details).toEqual([]);
    expect(summary.tone).toBe('critical');
  });

  it('points at the source folder, not at downloads, when no book was found at all', () => {
    const summary = summariseRun({ counts: counts({ notFound: 1204 }), problemCount: 1204 });

    expect(summary.headline).toBe('Sort complete, but no book was found in the source folder (1,204 books in the export).');
    expect(summary.details).toEqual([
      'None of the books in the export were found in the source folder. Check that the source folder is the one OpenAudible downloads your books into. In Docker, also check that it is mapped into the container.',
    ]);
    expect(summary.tone).toBe('critical');
  });

  it('describes an export with no books', () => {
    expect(summariseRun({ counts: counts() }).headline).toBe('Sort complete: the export lists no books.');
  });
});

describe('describeRoom', () => {
  it('says so only when what is to be copied is more than what is known to be free', () => {
    expect(describeRoom({ bytesToCopy: 4_200_000_000, freeBytes: 1_100_000_000 })).toBe(
      `There may not be enough room: ${formatBytes(4_200_000_000)} to copy, ${formatBytes(1_100_000_000)} free on the disk with your library.`
    );
    expect(describeRoom({ bytesToCopy: 10, freeBytes: 0 })).toContain('0 bytes free');
    expect(describeRoom({ bytesToCopy: 0, freeBytes: 0 })).toBeNull();
    expect(describeRoom({ bytesToCopy: 10, freeBytes: null })).toBeNull();
    expect(describeRoom({ bytesToCopy: 10 })).toBeNull();
  });
});

describe('formatDateTime', () => {
  const now = new Date(2026, 8, 29, 18, 0);

  it('names today, yesterday and tomorrow', () => {
    expect(formatDateTime(new Date(2026, 8, 29, 21, 14), now)).toMatch(/^today at /);
    expect(formatDateTime(new Date(2026, 8, 28, 21, 14), now)).toMatch(/^yesterday at /);
    expect(formatDateTime(new Date(2026, 8, 30, 9, 0), now)).toMatch(/^tomorrow at /);
  });

  it('gives a date further away', () => {
    expect(formatDateTime(new Date(2026, 9, 5, 9, 0), now)).not.toMatch(/^(today|yesterday|tomorrow)/);
  });
});

describe('formatRelative', () => {
  const now = new Date(2026, 8, 29, 18, 0);
  const later = (minutes) => new Date(now.getTime() + minutes * 60_000);

  it('rounds to the nearest sensible unit', () => {
    expect(formatRelative(later(180), now)).toBe('in 3 hours');
    expect(formatRelative(later(-5), now)).toBe('5 minutes ago');
    expect(formatRelative(later(1440), now)).toBe('in 24 hours');
    expect(formatRelative(later(2 * 1440), now)).toBe('in 2 days');
    expect(formatRelative(now, now)).toBe('now');
  });
});

describe('formatBytes', () => {
  it.each([
    [0, '0 bytes'],
    [999, '999 bytes'],
    [410_000_000, '410 MB'],
    [999_700_000, '1 GB'],
    [4_240_000_000, '4.2 GB'],
    [26_400_000_000_000, '26 TB'],
  ])('writes %s as "%s"', (bytes, expected) => {
    expect(formatBytes(bytes)).toBe(expected);
  });
});

describe('formatDay', () => {
  const now = new Date(2026, 11, 24, 12, 0);

  it('names the days close by, and gives the year only when it is another', () => {
    expect(formatDay(new Date(2026, 11, 24, 0, 5), now)).toBe('Today');
    expect(formatDay(new Date(2026, 11, 23, 23, 55), now)).toBe('Yesterday');
    expect(formatDay(new Date(2026, 9, 3), now)).not.toContain('2026');
    expect(formatDay(new Date(2025, 9, 3), now)).toContain('2025');
  });
});

describe('formatElapsed', () => {
  it.each([
    [20_000, 'less than a minute'],
    [12 * 60_000, '12 min'],
    [60 * 60_000, '1 h'],
    [65 * 60_000, '1 h 5 min'],
  ])('writes %s ms as "%s"', (ms, expected) => {
    expect(formatElapsed(0, ms)).toBe(expected);
  });
});

describe('summarisePreview', () => {
  it('leads with what a sort would do and how much it would copy', () => {
    const summary = summarisePreview({ counts: counts({ new: 12, moved: 3, upToDate: 1 }), bytesToCopy: 4_200_000_000 });

    expect(summary.headline).toBe('12 new · 3 moved · 4.2 GB to copy');
    expect(summary.details).toEqual(['1 book is already up to date.']);
    expect(summary.changes).toBe(15);
  });

  it('says plainly when nothing would happen, and when no book was found', () => {
    expect(summarisePreview({ counts: counts({ upToDate: 9 }) }).headline).toBe('Nothing would change.');
    expect(summarisePreview({ counts: counts() }).headline).toBe('The export lists no books.');

    const lost = summarisePreview({ counts: counts({ notFound: 9 }) });
    expect(lost.headline).toBe('No book was found in the source folder.');
    expect(lost.details[0]).toMatch(/^Check that the source folder is the one/);
  });
});

describe('splitInterval', () => {
  it.each([
    [360, 6, 'hour'],
    [1440, 1, 'day'],
    [90, 90, 'minute'],
    [10080, 7, 'day'],
  ])('gives %s minutes in the largest unit that divides it', (minutes, amount, unit) => {
    expect(splitInterval(minutes)).toEqual({ amount, unit });
  });
});

describe('describeSchedule', () => {
  it.each([
    [{ mode: 'off' }, 'Only when you press Start sorting'],
    [{ mode: 'changes' }, 'When new books arrive'],
    [{ mode: 'interval', intervalMinutes: 360 }, 'Every 6 hours'],
    [{ mode: 'daily', time: '21:30' }, `Every day at ${formatClock('21:30')}`],
    [{ mode: 'weekly', day: 'wednesday', time: '03:00' }, `Every Wednesday at ${formatClock('03:00')}`],
  ])('puts %j in words', (setting, words) => {
    expect(describeSchedule(scheduleSetting(setting))).toBe(words);
  });
});

/** A zone with another clock than the one the tests run in, and how far ahead of UTC it is, all year. */
const ELSEWHERE =
  new Date(2026, 9, 1).getTimezoneOffset() === 0 ? { timeZone: 'Asia/Kolkata', minutes: 330 } : { timeZone: 'UTC', minutes: 0 };
/** The moment the clock there reads this on October `day`, 2026. */
const thereAt = (day, hour) => new Date(Date.UTC(2026, 9, day, hour) - ELSEWHERE.minutes * 60_000);

describe('formatServerTime', () => {
  const now = new Date();

  it('says nothing for a server whose clock agrees, or in a zone the browser does not know', () => {
    expect(formatServerTime(Intl.DateTimeFormat().resolvedOptions().timeZone, now)).toBeNull();
    expect(formatServerTime('W. Europe Standard Time', now)).toBeNull();
    expect(formatServerTime(undefined, now)).toBeNull();
  });

  it('says what the server reads when its clock differs', () => {
    expect(formatServerTime(ELSEWHERE.timeZone, thereAt(1, 12))).toBe(formatClock('12:00'));
  });
});

describe('summariseSchedule', () => {
  // Midday on a Thursday, so that hours either way stay on the same day.
  const now = new Date(2026, 9, 1, 12, 0);
  const at = (...parts) => new Date(...parts).toISOString();
  const inMinutes = (minutes) => new Date(now.getTime() + minutes * 60_000).toISOString();

  /** The backend's answer about the chosen schedule. */
  const summarise = (setting, status = {}, run = { state: 'idle' }) => {
    const chosen = scheduleSetting(setting);
    return summariseSchedule(chosen, scheduleResponse({ ...chosen, ...status }), run, now);
  };
  const watch = (state, fields) => ({ watch: { state, lastCheckedUtc: inMinutes(-1), changeSeenUtc: null, message: null, ...fields } });

  it('says nothing happens on its own while it is off', () => {
    expect(summarise({ mode: 'off' })).toEqual({
      state: 'off',
      text: 'Nothing is sorted until you press Start sorting.',
      detail: null,
    });
  });

  it.each([
    [watch('waiting'), 'waiting', 'Waiting for new books. Checked a minute ago.'],
    [watch('waiting', { lastCheckedUtc: inMinutes(0) }), 'waiting', 'Waiting for new books. Checked just now.'],
    [watch('waiting', { lastCheckedUtc: inMinutes(-7) }), 'waiting', 'Waiting for new books. Checked 7 minutes ago.'],
    [watch('waiting', { lastCheckedUtc: null }), 'waiting', 'Waiting for new books.'],
    [{ watch: null }, 'waiting', 'Waiting for new books.'],
    [watch('settling'), 'settling', 'New files found. Sorting when they have finished downloading.'],
    [
      watch('unavailable', { message: 'The source folder is empty.' }),
      'unavailable',
      "Can't look for new books: The source folder is empty.",
    ],
  ])('says how the wait for new books goes: %j', (status, state, text) => {
    expect(summarise({ mode: 'changes' }, status)).toMatchObject({ state, text });
  });

  it('names the file the rest wait for', () => {
    const message = 'Waiting for Dune.m4b, which is still empty.';
    expect(summarise({ mode: 'changes' }, watch('settling', { message })).detail).toBe(message);
  });

  it('says when the next sort by the clock is', () => {
    const next = (setting, nextRunUtc) => summarise(setting, { nextRunUtc }).text;

    expect(next({ mode: 'daily' }, at(2026, 9, 2, 3, 0))).toBe(`Next sort tomorrow at ${formatClock('03:00')}.`);
    expect(next({ mode: 'weekly' }, at(2026, 9, 4, 3, 0))).toBe(`Next sort on Sunday at ${formatClock('03:00')}.`);
    // A week on, the name of the day alone would mean today.
    expect(next({ mode: 'weekly', day: 'thursday' }, at(2026, 9, 8, 3, 0))).toMatch(/^Next sort on .*8.* at /);
    expect(next({ mode: 'interval', intervalMinutes: 180 }, inMinutes(180))).toBe(
      `Next sort today at ${formatClock('15:00')} (in 3 hours).`
    );
  });

  it("gives a time of day by the server's clock, as it was chosen", () => {
    const { timeZone } = ELSEWHERE;
    const nextRunUtc = thereAt(2, 3).toISOString();
    const text = (setting) => {
      const chosen = scheduleSetting(setting);
      const status = scheduleResponse({ ...chosen, nextRunUtc, timeZone });
      return summariseSchedule(chosen, status, null, thereAt(1, 12)).text;
    };

    expect(text({ mode: 'daily' })).toBe(`Next sort tomorrow at ${formatClock('03:00')}, server time.`);
    // An interval has no time of day of its own, so the reader's clock says it best.
    expect(text({ mode: 'interval', intervalMinutes: 900 })).toMatch(
      new RegExp(`^Next sort (today|tomorrow) at ${formatTime(nextRunUtc)} \\(in 15 hours\\)\\.$`)
    );
  });

  it('says only what was chosen until the backend has answered about it', () => {
    const chosen = scheduleSetting({ mode: 'daily', time: '21:30' });
    const before = scheduleResponse({ mode: 'daily', time: '03:00', nextRunUtc: at(2026, 9, 2, 3, 0) });

    expect(summariseSchedule(chosen, before, null, now).text).toBe(`Every day at ${formatClock('21:30')}.`);
    expect(summariseSchedule(chosen, null, null, now).text).toBe(`Every day at ${formatClock('21:30')}.`);
    expect(summariseSchedule(scheduleSetting({ mode: 'changes' }), before, null, now).text).toBe('Waiting for new books.');
  });

  it('says when a failed sort is retried and why it failed', () => {
    const lastRun = { counts: noCounts(), isCanceled: false, error: 'The disk is full.' };

    expect(summarise({ mode: 'daily' }, { retrying: true, nextRunUtc: inMinutes(15), lastRun })).toEqual({
      state: 'retrying',
      text: `Retrying today at ${formatClock('12:15')}.`,
      detail: 'Sort failed: The disk is full.',
    });
    expect(summarise({ mode: 'changes' }, { retrying: true, lastRun }).text).toBe('Retrying in a few minutes.');
    expect(summarise({ mode: 'daily' }, { retrying: true, nextRunUtc: inMinutes(-1), lastRun }).text).toBe('Retrying now.');
  });

  it('says a sort is retried because some books could not be sorted, and where to read why', () => {
    const lastRun = { counts: noCounts({ new: 3, failed: 1 }), isCanceled: false, error: null };

    expect(summarise({ mode: 'changes' }, { retrying: true, nextRunUtc: inMinutes(15), lastRun }).detail).toBe(
      '1 book could not be sorted. History says why.'
    );
  });

  it('says a sort is retried because the one started by hand that it waited for was canceled', () => {
    const lastRun = { trigger: 'manual', counts: noCounts({ new: 88 }), isCanceled: true, error: null };

    expect(summarise({ mode: 'daily' }, { retrying: true, nextRunUtc: inMinutes(15), lastRun }).detail).toBe(
      'Sort canceled after 88 books.'
    );
  });

  it('says why it cannot run, and when it tries again', () => {
    const blockedReason = 'The destination folder does not exist. Is the drive connected?';

    expect(summarise({ mode: 'daily' }, { blockedReason, retrying: true, nextRunUtc: inMinutes(15) })).toEqual({
      state: 'blocked',
      text: `Automatic sorting can't run: ${blockedReason}`,
      detail: `Trying again today at ${formatClock('12:15')}.`,
    });
    expect(summarise({ mode: 'changes' }, { blockedReason }).detail).toBeNull();
  });

  it.each([
    [{ mode: 'changes' }, 'scheduled', {}, 'New books arrived. They are being sorted now.'],
    [{ mode: 'daily' }, 'scheduled', {}, 'The scheduled sort is running now.'],
    [{ mode: 'changes' }, 'manual', {}, 'A sort is running now. After it, the next one waits for new books.'],
    [{ mode: 'interval', intervalMinutes: 360 }, 'manual', {}, 'A sort is running now. The next one follows 6 hours later.'],
    [{ mode: 'interval', intervalMinutes: 60 }, 'manual', {}, 'A sort is running now. The next one follows an hour later.'],
    [{ mode: 'daily' }, 'manual', { nextRunUtc: inMinutes(-1) }, 'A sort is already running. It counts as the one that is due now.'],
    [{ mode: 'off' }, 'manual', {}, 'A sort is running now. After it, nothing is sorted until you press Start sorting.'],
  ])('says what a running sort means for %j started by %s', (setting, trigger, status, text) => {
    expect(summarise(setting, status, { state: 'running', trigger })).toMatchObject({ state: 'running', text });
  });

  it('keeps a slot still ahead on the clock while a sort started by hand runs', () => {
    const run = { state: 'running', trigger: 'manual' };
    expect(summarise({ mode: 'daily' }, { nextRunUtc: at(2026, 9, 2, 3, 0) }, run).text).toMatch(/^Next sort tomorrow at /);
  });

  it('promises a sort in a moment only once its time has come', () => {
    expect(summarise({ mode: 'daily' }, { nextRunUtc: inMinutes(-1) }).text).toBe(
      'The next sort is due and starts in a moment.'
    );
  });
});

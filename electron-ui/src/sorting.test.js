import { describe, expect, it } from 'vitest';
import { compareBooks, filterBooks, sortKey } from './sorting';
import { durationMinutes, formatDuration } from './format';

const book = (overrides) => ({ title: 'A', author: 'A', ...overrides });
const order = (books, field, dir = 'asc') => [...books].sort(compareBooks(field, dir));

describe('durationMinutes', () => {
  // The shape a real OpenAudible export actually uses. Getting this wrong is not cosmetic: an
  // unrecognised duration is treated as missing, which sinks every book to the bottom of the
  // column and leaves the Duration sort doing nothing at all.
  it('reads a clock value', () => {
    expect(durationMinutes('18:22:00')).toBe(1102);
    expect(durationMinutes('27:23:00')).toBe(1643);
    expect(durationMinutes('0:45:00')).toBe(45);
    expect(durationMinutes('7:00:00')).toBe(420);
  });

  it('reads a clock value without seconds', () => {
    expect(durationMinutes('18:22')).toBe(1102);
  });

  it('drops seconds rather than rounding, so the shown value matches the sorted one', () => {
    expect(durationMinutes('1:30:59')).toBe(90);
  });

  it('does not mistake something that is not a clock for one', () => {
    expect(durationMinutes('1:75:00')).toBeNull();
    expect(durationMinutes('not a duration')).toBeNull();
  });

  it('reads hours and minutes', () => {
    expect(durationMinutes('12 hrs and 34 mins')).toBe(754);
    expect(durationMinutes('1 hr and 1 min')).toBe(61);
  });

  it('reads a value with only one part', () => {
    expect(durationMinutes('45 mins')).toBe(45);
    expect(durationMinutes('7 hrs')).toBe(420);
  });

  it('returns null for anything it does not understand', () => {
    expect(durationMinutes('')).toBeNull();
    expect(durationMinutes(null)).toBeNull();
    expect(durationMinutes('unknown')).toBeNull();
  });
});

describe('formatDuration', () => {
  it('abbreviates a clock value, which otherwise gives no sense of scale at a glance', () => {
    expect(formatDuration('18:22:00')).toBe('18h 22m');
    expect(formatDuration('0:45:00')).toBe('45m');
    expect(formatDuration('7:00:00')).toBe('7h');
  });

  it('abbreviates, because the column truncates the prose form to nothing useful', () => {
    expect(formatDuration('12 hrs and 34 mins')).toBe('12h 34m');
    expect(formatDuration('45 mins')).toBe('45m');
    expect(formatDuration('7 hrs')).toBe('7h');
  });

  it('passes through a value it cannot parse rather than dropping it', () => {
    expect(formatDuration('unknown')).toBe('unknown');
  });

  it('shows an em dash when there is nothing to show', () => {
    expect(formatDuration('')).toBe('—');
    expect(formatDuration(undefined)).toBe('—');
  });
});

describe('sorting by duration', () => {
  // Regression: sorting compared the raw text, so "45 mins" was read as 45 against the 9 of
  // "9 hrs and 9 mins" and a three-quarter-hour book was filed after a nine-hour one.
  it('orders by length, not by the leading number', () => {
    const books = [
      book({ title: 'nine hours', duration: '9 hrs and 9 mins' }),
      book({ title: 'forty five minutes', duration: '45 mins' }),
      book({ title: 'one hour', duration: '1 hr and 1 min' }),
    ];

    expect(order(books, 'duration').map((b) => b.title)).toEqual([
      'forty five minutes',
      'one hour',
      'nine hours',
    ]);
  });

  // Clock values sort as text in the wrong order too: "9:00:00" reads after "18:22:00".
  it('orders clock values by length', () => {
    const books = [
      book({ title: 'longest', duration: '35:56:00' }),
      book({ title: 'shortest', duration: '9:14:00' }),
      book({ title: 'middle', duration: '18:22:00' }),
    ];

    expect(order(books, 'duration').map((b) => b.title)).toEqual(['shortest', 'middle', 'longest']);
  });

  it('orders a library that mixes both spellings', () => {
    const books = [
      book({ title: 'clock long', duration: '27:23:00' }),
      book({ title: 'prose short', duration: '45 mins' }),
      book({ title: 'clock short', duration: '2:10:00' }),
      book({ title: 'prose long', duration: '30 hrs' }),
    ];

    expect(order(books, 'duration').map((b) => b.title)).toEqual([
      'prose short',
      'clock short',
      'clock long',
      'prose long',
    ]);
  });

  it('sinks books with an unreadable duration, in both directions', () => {
    const books = [
      book({ title: 'unreadable', duration: 'unknown' }),
      book({ title: 'short', duration: '10 mins' }),
      book({ title: 'long', duration: '10 hrs' }),
    ];

    expect(order(books, 'duration', 'asc').map((b) => b.title)).toEqual(['short', 'long', 'unreadable']);
    expect(order(books, 'duration', 'desc').map((b) => b.title)).toEqual(['long', 'short', 'unreadable']);
  });
});

describe('sorting by series', () => {
  // Regression: the key was seriesName alone, so every book in a series tied and kept whatever
  // order the export used — routinely #10 above #2.
  it('orders books within a series by their sequence', () => {
    const books = [
      book({ title: 'tenth', seriesName: 'Numbers', seriesSequence: '10' }),
      book({ title: 'second', seriesName: 'Numbers', seriesSequence: '2' }),
      book({ title: 'first', seriesName: 'Numbers', seriesSequence: '1' }),
    ];

    expect(order(books, 'seriesName').map((b) => b.title)).toEqual(['first', 'second', 'tenth']);
  });

  it('handles a fractional sequence', () => {
    const books = [
      book({ title: 'two', seriesName: 'S', seriesSequence: '2' }),
      book({ title: 'one and a half', seriesName: 'S', seriesSequence: '1.5' }),
      book({ title: 'one', seriesName: 'S', seriesSequence: '1' }),
    ];

    expect(order(books, 'seriesName').map((b) => b.title)).toEqual(['one', 'one and a half', 'two']);
  });

  it('groups by series name before sequence', () => {
    const books = [
      book({ title: 'b1', seriesName: 'Bravo', seriesSequence: '1' }),
      book({ title: 'a2', seriesName: 'Alpha', seriesSequence: '2' }),
      book({ title: 'a1', seriesName: 'Alpha', seriesSequence: '1' }),
    ];

    expect(order(books, 'seriesName').map((b) => b.title)).toEqual(['a1', 'a2', 'b1']);
  });

  it('sinks standalone books', () => {
    const books = [
      book({ title: 'standalone' }),
      book({ title: 'in a series', seriesName: 'S', seriesSequence: '1' }),
    ];

    expect(order(books, 'seriesName').map((b) => b.title)).toEqual(['in a series', 'standalone']);
  });
});

describe('sorting by title and rating', () => {
  it('orders titles naturally, so 2 comes before 10', () => {
    const books = [book({ title: 'Book 10' }), book({ title: 'Book 2' }), book({ title: 'Book 1' })];
    expect(order(books, 'title').map((b) => b.title)).toEqual(['Book 1', 'Book 2', 'Book 10']);
  });

  it('ignores case and accents when ordering', () => {
    const books = [book({ title: 'Zebra' }), book({ title: 'Ápple' }), book({ title: 'banana' })];
    expect(order(books, 'title').map((b) => b.title)).toEqual(['Ápple', 'banana', 'Zebra']);
  });

  it('compares ratings as numbers and sinks unrated books', () => {
    const books = [
      book({ title: 'unrated', aveRating: 0 }),
      book({ title: 'good', aveRating: 4.5 }),
      book({ title: 'better', aveRating: 4.9 }),
    ];

    expect(order(books, 'aveRating', 'desc').map((b) => b.title)).toEqual(['better', 'good', 'unrated']);
  });
});

describe('sortKey', () => {
  it('falls back to the named field for a plain column', () => {
    expect(sortKey(book({ narratedBy: 'Simon Vance' }), 'narratedBy')).toBe('Simon Vance');
  });
});

describe('filterBooks', () => {
  const library = [
    book({ title: 'The Hobbit', author: 'Tolkien', narratedBy: 'Rob Inglis', seriesName: 'Middle-earth' }),
    book({ title: 'Dune', author: 'Herbert', narratedBy: 'Simon Vance' }),
  ];

  it('returns everything for a blank query', () => {
    expect(filterBooks(library, '')).toHaveLength(2);
    expect(filterBooks(library, '   ')).toHaveLength(2);
  });

  it('matches title, author, narrator and series', () => {
    expect(filterBooks(library, 'hobbit')).toHaveLength(1);
    expect(filterBooks(library, 'herbert')).toHaveLength(1);
    expect(filterBooks(library, 'vance')).toHaveLength(1);
    expect(filterBooks(library, 'middle')).toHaveLength(1);
  });

  it('ignores case and surrounding whitespace', () => {
    expect(filterBooks(library, '  DUNE ')).toHaveLength(1);
  });

  it.each([
    ['Arsene', 'Arsène Lupin'],
    ['Arsène', 'Arse\u0300ne Lupin'],
    ['cafe olfass istanbul', 'Café Ölfaß İstanbul'],
    ['nesbo', 'Nesbø'],
    ['ender’s', "Ender's Game"],
    ['ender´s', "Ender's Game"],
    ["ender's", 'Ender´s Game'],
    ["ender's", 'Ender’s Game'],
    ['чеховъ', 'ЧЕХОВЪ'],
  ])('finds by %s the title %s', (query, title) => {
    expect(filterBooks([book({ title })], query)).toHaveLength(1);
  });

  it('keeps the vowels of scripts that write them as marks', () => {
    expect(filterBooks([book({ title: 'की' })], 'का')).toHaveLength(0);
    expect(filterBooks([book({ title: 'की' })], 'की')).toHaveLength(1);
  });

  it('tolerates books missing the fields it searches', () => {
    expect(() => filterBooks([{ title: 'Only a title' }], 'title')).not.toThrow();
  });
});

import { describe, expect, it } from 'vitest';
import { arrangeShelves, besideRow, layOut, readShelves, SPINE, spineWidth } from '../shelves';

let next = 0;
const book = (title, seriesName, seriesSequence, overrides = {}) => ({
  index: next++,
  title,
  author: 'Dennis E. Taylor',
  seriesName,
  seriesSequence,
  duration: '10:00:00',
  ...overrides,
});
const series = (...sequences) => sequences.map((sequence) => book(`Book ${sequence}`, 'Bobiverse', sequence));

const BY_NAME = { field: 'name', dir: 'asc' };
const shelvesOf = (books, shown = null, sort = BY_NAME) => arrangeShelves(readShelves(books), shown, sort);

/** One shelf as it reads from left to right: titles, and gaps as [from, to]. */
function reading(books) {
  const { rows } = layOut(shelvesOf(books), 5000);
  return rows.flatMap((row) => row.groups.flatMap(({ items }) => items.map(({ book: own, gap }) => (own ? own.title : [gap.from, gap.to]))));
}

describe('a series shelf', () => {
  it('stands the books in order, 10 after 2, with the unnumbered ones last', () => {
    expect(reading([book('No number', 'Bobiverse', null), ...series('10', '2', '1', '3', '4', '5', '6', '7', '8', '9')])).toEqual([
      ...['1', '2', '3', '4', '5', '6', '7', '8', '9', '10'].map((number) => `Book ${number}`),
      'No number',
    ]);
  });

  it('leaves one gap where whole numbers are missing, the ones before the first book included', () => {
    expect(reading(series('3', '5', '9'))).toEqual([[1, 2], 'Book 3', [4, 4], 'Book 5', [6, 8], 'Book 9']);
    expect(shelvesOf(series('3', '5', '9'))[0].missingCount).toBe(6);
  });

  it('never makes up a missing book from a decimal, a range, a year or no number at all', () => {
    expect(reading(series('1', '1.5', '2.5'))).toEqual(['Book 1', 'Book 1.5', 'Book 2.5']);
    expect(reading(series('1-3', '4'))).toEqual(['Book 1-3', 'Book 4']);
    expect(reading(series('1984'))).toEqual(['Book 1984']);
    expect(reading([book('One', 'Bobiverse', ''), book('Two', 'Bobiverse', null)])).toEqual(['One', 'Two']);
  });

  it('goes by the numbers a sort files the books under, however the export writes them', () => {
    const readingOf = (...sequences) => [reading(series(...sequences)), shelvesOf(series(...sequences))[0].missingCount];

    expect(readingOf('1 - 3', '4')).toEqual([['Book 1 - 3', 'Book 4'], 0]);
    expect(readingOf('1\u20133', '4')).toEqual([['Book 1\u20133', 'Book 4'], 0]);
    expect(readingOf('1', '2', '.5')).toEqual([['Book .5', 'Book 1', 'Book 2'], 0]);
    expect(readingOf('3', '2', '1,5', '1')).toEqual([['Book 1', 'Book 1,5', 'Book 2', 'Book 3'], 0]);
    expect(readingOf('1, 2, 3', '5')).toEqual([['Book 1, 2, 3', [4, 4], 'Book 5'], 1]);
    // Digits nobody counts by here.
    expect(readingOf('\u0663', '1')).toEqual([['Book 1', 'Book \u0663'], 0]);
  });

  it('makes up no gap from a number that is not one of the series', () => {
    expect(reading(series('1 - 22nd edition', '2'))).toEqual(['Book 1 - 22nd edition', 'Book 2']);
    expect(reading(series('1 of 5', '2 of 5'))).toEqual(['Book 1 of 5', 'Book 2 of 5']);
    expect(reading(series('1/8'))).toEqual(['Book 1/8']);
    expect(shelvesOf(series('1/8'))[0].missingCount).toBe(0);
    expect(reading(series('1', '2-1', '3'))).toEqual(['Book 1', 'Book 2-1', 'Book 3']);
  });

  it('draws every gap it counts, also those before a number further on in a list', () => {
    expect(reading(series('1, 5', '3'))).toEqual(['Book 1, 5', [2, 2], 'Book 3', [4, 4]]);
    expect(shelvesOf(series('1, 5', '3'))[0].missingCount).toBe(2);
  });

  it('puts a novella between the two missing books it comes between', () => {
    expect(reading(series('1', '2.5', '4'))).toEqual(['Book 1', [2, 2], 'Book 2.5', [3, 3], 'Book 4']);
  });

  it('is one shelf however the name is written, and whoever wrote each book', () => {
    const shelves = shelvesOf([
      book('Horus Rising', 'The Horus Heresy', '1', { author: 'Dan Abnett' }),
      book('False Gods', ' the horus heresy ', '2', { author: 'Graham McNeill, Toby Longworth - introduction' }),
    ]);
    expect(shelves).toHaveLength(1);
    expect(shelves[0].authors).toEqual(['Dan Abnett', 'Graham McNeill']);
  });

  it('is one shelf for the spellings a sort gives one folder', () => {
    const books = [book('One', 'Butler Stories', '1'), book('Two', 'The Butler Stories Series', '2')];
    expect(reading(books)).toEqual(['One', 'Two']);
    expect(shelvesOf(books)[0].name).toBe('Butler Stories');
  });

  it('does not call a book missing that a filter hides', () => {
    const books = series('1', '2', '3');
    const [shelf] = shelvesOf(books, new Set([books[0].index, books[2].index]));
    expect(shelf.shown.map(({ title }) => title)).toEqual(['Book 1', 'Book 3']);
    expect(shelf.missing).toEqual([]);

    // Nor does it draw the gaps there are, with the hidden books' places closed up between them.
    const gappy = series('2', '4', '6');
    const { rows } = layOut(shelvesOf(gappy, new Set([gappy[2].index])), 5000);
    expect(rows[0].groups[0].items).toHaveLength(1);
  });
});

describe('the bookcase', () => {
  it('leaves out series with nothing to show, and keeps the books in none for last', () => {
    const books = [book('Emma', '', null), ...series('1'), book('Mort', 'Discworld', '4'), book('Dune', 'Dune', '1')];
    const names = (shelves) => shelves.map(({ name }) => name);

    expect(names(shelvesOf(books))).toEqual(['Bobiverse', 'Discworld', 'Dune', 'Not in a series']);
    expect(names(shelvesOf(books, null, { field: 'name', dir: 'desc' }))).toEqual(['Dune', 'Discworld', 'Bobiverse', 'Not in a series']);
    expect(names(shelvesOf(books, null, { field: 'missing', dir: 'desc' }))[0]).toBe('Discworld');
    expect(names(shelvesOf(books, new Set([books[2].index])))).toEqual(['Discworld']);
  });

  it('shares a board between short series, and carries a long one over to the next without a second heading', () => {
    const long = Array.from({ length: 30 }, (_, i) => book(`Part ${i + 1}`, 'Zodiac', String(i + 1)));
    const { rows, places } = layOut(shelvesOf([...series('1', '2'), book('Dune', 'Dune', '1'), ...long]), 700);

    expect(rows.map(({ groups }) => groups.map(({ shelf }) => shelf.name))).toEqual([['Bobiverse', 'Dune'], ['Zodiac'], ['Zodiac']]);
    expect(rows.map(({ headed }) => headed)).toEqual([true, true, false]);
    for (const row of rows) {
      for (const { left, items } of row.groups) expect(left + items.at(-1).left + items.at(-1).width).toBeLessThanOrEqual(700);
    }
    // Every book has its own place, in reading order.
    expect(places).toHaveLength(33);
  });

  it('moves up and down to the nearest book on the next board', () => {
    const books = Array.from({ length: 40 }, (_, i) => book(`Part ${i + 1}`, 'Zodiac', String(i + 1)));
    const layout = layOut(shelvesOf(books), 350);
    const perRow = Math.floor((350 + SPINE.gap) / (spineWidth(books[0]) + SPINE.gap));

    expect(besideRow(layout, 3, 1)).toBe(3 + perRow);
    expect(besideRow(layout, 3 + perRow, -1)).toBe(3);
    expect(besideRow(layout, 3, -1)).toBe(3);
  });

  it('makes a longer book a thicker spine, within what can still be read and held', () => {
    const width = (duration) => spineWidth({ duration });
    expect(width('24:00:00')).toBeGreaterThan(width('12:00:00'));
    expect(width('0:14:00')).toBe(SPINE.min);
    expect(width('90:00:00')).toBe(SPINE.max);
    expect(width('unknown')).toBe(SPINE.unknown);
  });
});

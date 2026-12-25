import { describe, expect, it } from 'vitest';
// The backend's own lists of when two names are the same and of what the numbers in an export mean, which its
// tests go through too.
import NAME_KEYS from '../../AudioFileSorter.Tests/name-keys.json';
import SERIES_NUMBERS from '../../AudioFileSorter.Tests/series-numbers.json';
import { bookFileStem, bookFolderPath, bookFolders, cleanSegment, FOLDER_LAYOUTS, nameKey, nameTogether, sequenceNumbers, seriesKey, seriesNumber } from './layout';

const LEGION = {
  title: 'We Are Legion (We Are Bob)',
  shortTitle: 'We Are Legion',
  author: 'Dennis E. Taylor',
  seriesName: 'Bobiverse',
  seriesSequence: 'Book 1',
};

const inEveryLayout = (book) => FOLDER_LAYOUTS.map(({ value }) => bookFolderPath(book, value));

describe('the folder layouts', () => {
  it('files a numbered series book differently in each', () => {
    expect(inEveryLayout(LEGION)).toEqual([
      'Dennis E. Taylor/Bobiverse/Book 1',
      'Dennis E. Taylor/Bobiverse/Book 1 - We Are Legion',
      'Dennis E. Taylor/Bobiverse/We Are Legion',
      'Dennis E. Taylor/We Are Legion',
    ]);
  });

  it('gives a series book without a number a folder with its title', () => {
    expect(inEveryLayout({ ...LEGION, seriesSequence: null })).toEqual([
      'Dennis E. Taylor/Bobiverse/We Are Legion',
      'Dennis E. Taylor/Bobiverse/We Are Legion',
      'Dennis E. Taylor/Bobiverse/We Are Legion',
      'Dennis E. Taylor/We Are Legion',
    ]);
  });

  it('files a book outside a series under its author, whatever its sequence says', () => {
    const martian = { title: 'The Martian', author: 'Andy Weir', seriesSequence: '1' };
    expect(new Set(inEveryLayout(martian))).toEqual(new Set(['Andy Weir/The Martian']));
  });

  it('marks the folder that carries the number', () => {
    expect(bookFolders(LEGION).map(({ numbered }) => numbered)).toEqual([false, false, true]);
  });
});

describe('names taken from an export', () => {
  it('leaves out contributors and publishers, as the backend does', () => {
    const under = (author) => bookFolders({ ...LEGION, author })[0].name;
    expect(under('Homer, Emily Wilson - translator')).toBe('Homer');
    expect(under('Emily Wilson - translator, Homer')).toBe('Homer');
    expect(under('Garrett Fagan, The Great Courses')).toBe('Garrett Fagan');
    expect(under('Neil Gaiman, Terry Pratchett, neil gaiman')).toBe('Neil Gaiman, Terry Pratchett');
    expect(under('n/a')).toBe('Unknown');
  });

  it('never lets a value become more than one folder, or a name Windows refuses', () => {
    expect(cleanSegment('../../etc/passwd')).toBe('etcpasswd');
    expect(cleanSegment('Who? What: "Where"')).toBe('Who What Where');
    expect(cleanSegment('...And Ladies of the Club.')).toBe('And Ladies of the Club');
    expect(cleanSegment('CON')).toBe('_CON');
    expect(cleanSegment('Contact')).toBe('Contact');
    expect(cleanSegment(' . ')).toBeNull();
    expect(cleanSegment('x'.repeat(300))).toHaveLength(200);
    // Counted in bytes too, which is what file systems count.
    expect(cleanSegment('ж'.repeat(150))).toBe('ж'.repeat(100));
  });

  it.each(SERIES_NUMBERS)('reads the sequence %j as the number %j, as the backend does', (sequence, number) => {
    expect(seriesNumber(sequence)).toBe(number);
  });

  it('reads every number of a list, with no comma between two of them taken for a decimal one', () => {
    const numbers = (sequence) => sequenceNumbers(sequence).map(({ first, last }) => (last ? `${first}-${last}` : first));
    expect(numbers('1, 2, 3')).toEqual(['1', '2', '3']);
    expect(numbers('1,2,5')).toEqual(['1', '2', '5']);
    expect(numbers('1, 2,5')).toEqual(['1', '2', '5']);
    expect(numbers('1 ,5')).toEqual(['1', '5']);
    expect(numbers('1 - 3 and 4,5')).toEqual(['1-3', '4', '5']);
    expect(numbers('1,5')).toEqual(['1.5']);
    expect(numbers('1; 2 & 3 + 4, and 5 und 6')).toEqual(['1', '2', '3', '4', '5', '6']);
    expect(numbers(null)).toEqual([]);
  });

  it.each([
    ['1 - 22nd edition', '1'],
    ['1, 22nd edition', '1'],
    ['1 of 5', '1'],
    ['1/8', '1'],
    ['Season 2 Book 1', '2'],
    ['3 (2019)', '3'],
  ])('takes nothing but the first number of %j, which is no list', (sequence, number) => {
    expect(sequenceNumbers(sequence)).toEqual([{ first: number, last: null }]);
  });

  it('names the file after the first thing the export has', () => {
    expect(bookFileStem({ title: 'Emma' })).toBe('Emma');
    expect(bookFileStem({ filename: 'C:\\Books\\Emma_ep7.aax' })).toBe('Emma_ep7');
    expect(bookFileStem({ asin: 'B000000001' })).toBe('B000000001');
    expect(bookFileStem({})).toBe('Unknown');
  });
});

describe('a book among the rest of the library', () => {
  const together = (books, layout) =>
    nameTogether(books, layout).map((book) => `${bookFolderPath(book, layout)}/${bookFileStem(book)}`);

  // As FolderLayoutTests has them for the backend.
  const editions = [
    { asin: '1', title: 'Meditations', shortTitle: 'Meditations', author: 'Marcus Aurelius' },
    { asin: '2', title: 'Meditations: A New Translation', shortTitle: 'Meditations', author: 'Marcus Aurelius' },
  ];

  it('has its full title where another has the same short one', () => {
    expect(together(editions)).toEqual([
      'Marcus Aurelius/Meditations/Meditations',
      'Marcus Aurelius/Meditations A New Translation/Meditations A New Translation',
    ]);
  });

  it('keeps the short title where there is no other, the other is the same book, or the number tells them apart', () => {
    expect(together([editions[1]])).toEqual(['Marcus Aurelius/Meditations/Meditations']);
    expect(together([editions[1], { ...editions[0], asin: '2' }])[0]).toBe('Marcus Aurelius/Meditations/Meditations');
    const thrawn = { asin: '3', title: 'Star Wars: Thrawn', shortTitle: 'Star Wars', author: 'Timothy Zahn', seriesName: 'Thrawn', seriesSequence: '1' };
    const treason = { ...thrawn, asin: '4', title: 'Star Wars: Treason', seriesSequence: '3' };
    expect(together([thrawn, treason])).toEqual(['Timothy Zahn/Thrawn/Book 1/Star Wars', 'Timothy Zahn/Thrawn/Book 3/Star Wars']);
    expect(together([thrawn, treason], 'authorTitle')).toEqual([
      'Timothy Zahn/Star Wars Thrawn/Star Wars Thrawn',
      'Timothy Zahn/Star Wars Treason/Star Wars Treason',
    ]);
  });

  it.each(NAME_KEYS)('compares %j as the backend does', (name, key, ofSeries) => {
    expect([nameKey(name), seriesKey(name)]).toEqual([key, ofSeries]);
  });

  it('is under one spelling of its author and series', () => {
    const rings = { title: 'The Two Towers', author: 'J.R.R. Tolkien', seriesName: 'The Lord of the Rings', seriesSequence: '2' };
    expect(together([rings, { ...rings, author: 'J. R. R. Tolkien', seriesName: 'Lord of the Rings Series', seriesSequence: '3' }])[1]).toBe(
      'J.R.R. Tolkien/The Lord of the Rings/Book 3/The Two Towers'
    );
  });
});

import { describe, expect, it } from 'vitest';
import { bookFileStem, bookFolderPath, bookFolders, cleanSegment, FOLDER_LAYOUTS, seriesNumber } from './layout';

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

  it('reads the number out of a sequence', () => {
    expect(seriesNumber('Book 2.5')).toBe('2.5');
    expect(seriesNumber('1-3')).toBe('1-3');
    expect(seriesNumber('Omnibus')).toBeNull();
    expect(seriesNumber(null)).toBeNull();
  });

  it('names the file after the first thing the export has', () => {
    expect(bookFileStem({ title: 'Emma' })).toBe('Emma');
    expect(bookFileStem({ filename: 'C:\\Books\\Emma_ep7.aax' })).toBe('Emma_ep7');
    expect(bookFileStem({ asin: 'B000000001' })).toBe('B000000001');
    expect(bookFileStem({})).toBe('Unknown');
  });
});

import { describe, expect, it } from 'vitest';
import { applicableFilters, applyFilters, countActive, NO_FILTERS, readFacets } from '../facets';
import { plainParagraphs } from '../plainText';
import { summarizeLibrary } from '../summary';

const BOOKS = [
  { index: 0, title: 'Good Omens', author: 'Terry Pratchett, Neil Gaiman', genre: 'Fantasy:Humor', language: 'english', duration: '12:00:00' },
  { index: 1, title: 'Mort', author: 'Terry Pratchett', genre: 'Fantasy', language: 'english', seriesName: 'Discworld', duration: '8:00:00' },
  { index: 2, title: 'Emma', author: 'Jane Austen, Someone Else - introduction', genre: 'Mystery, Thriller & Suspense', language: 'german', duration: null },
];
const titles = (books) => books.map(({ title }) => title);

describe('filters', () => {
  const facets = readFacets(BOOKS);

  it('offers each author, genre and language with how many books have it', () => {
    expect(facets.author.options).toEqual([
      { value: 'Jane Austen', count: 1 },
      { value: 'Neil Gaiman', count: 1 },
      { value: 'Terry Pratchett', count: 2 },
    ]);
    expect(facets.genre.options.map(({ value }) => value)).toEqual(['Fantasy', 'Humor', 'Mystery, Thriller & Suspense']);
    expect(facets.language.options.map(({ value }) => value)).toEqual(['English', 'German']);
  });

  it('keeps the books that fit all of them', () => {
    const only = (filters, inSource = null) => titles(applyFilters(BOOKS, { ...NO_FILTERS, ...filters }, facets, inSource));

    expect(only({})).toEqual(['Good Omens', 'Mort', 'Emma']);
    expect(only({ author: 'Terry Pratchett' })).toEqual(['Good Omens', 'Mort']);
    expect(only({ author: 'Terry Pratchett', genre: 'Humor' })).toEqual(['Good Omens']);
    expect(only({ files: 'downloaded' }, [true, false, true])).toEqual(['Good Omens', 'Emma']);
    expect(only({ files: 'missing' }, [true, false, true])).toEqual(['Mort']);
  });

  it('drops one this library can no longer answer, rather than showing an empty page', () => {
    const filters = { files: 'missing', author: 'Somebody Gone', genre: 'Fantasy', language: '' };

    expect(applicableFilters(filters, facets, null)).toEqual({ files: 'all', author: '', genre: 'Fantasy', language: '' });
    expect(countActive(applicableFilters(filters, facets, null))).toBe(1);
  });
});

describe('the library in one sentence', () => {
  const sentence = (books) => Object.values(summarizeLibrary(books)).join('');

  it('counts the books, the people who wrote them, the series and the hours', () => {
    expect(sentence(BOOKS)).toBe('3 audiobooks by 3 authors, with 1 series and 20 hours of listening');
  });

  it('leaves out what the export does not say', () => {
    expect(sentence([{ title: 'A' }])).toBe('1 audiobook');
    expect(sentence([{ title: 'A', author: 'B' }])).toBe('1 audiobook by 1 author');
    expect(sentence([{ title: 'A', duration: '0:45:00' }])).toBe('1 audiobook with 45 minutes of listening');
  });
});

describe("a publisher's description", () => {
  it('becomes paragraphs of plain text', () => {
    expect(plainParagraphs('<p>A <b>remarkable</b>\n story &amp; a favorite.</p><p>One<br/>Two</p>')).toEqual([
      'A remarkable story & a favorite.',
      'One',
      'Two',
    ]);
  });

  it('keeps the line breaks of text without tags', () => {
    expect(plainParagraphs('First.\n\nSecond, where 1 < 2.')).toEqual(['First.', 'Second, where 1 < 2.']);
  });

  it('never runs or shows what it carries besides text', () => {
    expect(plainParagraphs('<script>alert(1)</script><style>p{}</style><p>Safe<img src=x onerror="alert(1)"></p>')).toEqual(['Safe']);
  });

  it('is nothing for nothing', () => {
    expect(plainParagraphs(null)).toEqual([]);
    expect(plainParagraphs(' <p> </p> ')).toEqual([]);
  });
});

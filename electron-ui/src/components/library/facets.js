import { bookAuthors } from '../../layout';
import { collator } from '../../sorting';

// Not a comma, which is part of one genre's name in "Mystery, Thriller & Suspense".
const GENRE_SEPARATORS = /[:;|>\n]/;

/** Nothing filtered out. `files` is 'all', 'downloaded' or 'missing'; the others are a name, '' for any. */
export const NO_FILTERS = { files: 'all', author: '', genre: '', language: '' };

/** The filters that go by what the export says. */
export const FACETS = [
  { key: 'author', label: 'Author', any: 'All authors' },
  { key: 'genre', label: 'Genre', any: 'All genres' },
  { key: 'language', label: 'Language', any: 'All languages' },
];

const unique = (values) => [...new Set(values.map((value) => value.trim()).filter(Boolean))];

/** "english" as "English": OpenAudible writes languages in lower case. */
export function languageName(language) {
  const name = String(language ?? '').trim();
  return name && name[0].toUpperCase() + name.slice(1);
}

export function bookGenres(book) {
  return unique(String(book.genre ?? '').split(GENRE_SEPARATORS));
}

const READ = {
  author: bookAuthors,
  genre: bookGenres,
  language: (book) => unique([languageName(book.language)]),
};

/**
 * Everything the books can be filtered by: for each facet, what each book has (by `book.index`), and the
 * values to choose from with how many books have each. Worked out once per library, since taking the
 * author cells of ten thousand books apart on every keystroke would be felt.
 */
export function readFacets(books) {
  return Object.fromEntries(
    FACETS.map(({ key }) => {
      const values = [];
      const counts = new Map();
      for (const book of books) {
        const own = READ[key](book);
        values[book.index] = own;
        for (const value of own) counts.set(value, (counts.get(value) ?? 0) + 1);
      }
      const options = [...counts]
        .map(([value, count]) => ({ value, count }))
        .sort((a, b) => collator.compare(a.value, b.value));
      return [key, { values, options }];
    })
  );
}

/**
 * The filters as they apply to this library: one that names something the library no longer has (the
 * export was read again), or asks about files before they are known, would leave the page empty with
 * nothing on it to say why.
 */
export function applicableFilters(filters, facets, inSource) {
  const applicable = { ...filters, files: inSource ? filters.files : 'all' };
  for (const { key } of FACETS) {
    if (!facets[key].options.some(({ value }) => value === filters[key])) applicable[key] = '';
  }
  return applicable;
}

export function countActive(filters) {
  return Object.keys(NO_FILTERS).filter((key) => filters[key] !== NO_FILTERS[key]).length;
}

export function applyFilters(books, filters, facets, inSource) {
  if (countActive(filters) === 0) return books;

  return books.filter(
    ({ index }) =>
      (filters.files === 'all' || Boolean(inSource[index]) === (filters.files === 'downloaded')) &&
      FACETS.every(({ key }) => !filters[key] || facets[key].values[index].includes(filters[key]))
  );
}

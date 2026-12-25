import { durationMinutes } from './format';

export const SEARCH_FIELDS = ['title', 'author', 'seriesName', 'narratedBy'];

export const SORT_LABELS = {
  title: 'title',
  author: 'author',
  seriesName: 'series',
  narratedBy: 'narrator',
  duration: 'duration',
  aveRating: 'rating',
  releaseDate: 'release date',
  purchaseDate: 'date bought',
};

// Natural ordering, so "Book 2" sorts before "Book 10" and accented names file where a reader
// expects. Built once rather than per comparison: constructing a collator is not cheap, and doing
// it inside the sort callback made large libraries noticeably slow to reorder.
export const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });

/**
 * What a column sorts on, which is not always the field it is named after.
 *
 * A column has to sort by what it shows. Sorting Series on `seriesName` alone left every book in a
 * series tied, so they kept whatever order the export happened to use — #10 above #2. Sorting
 * Duration on the raw text put a 45 minute book after a 9 hour one, because "45" reads as larger
 * than "9". Both are keyed on the meaning of the value rather than its spelling.
 */
const SORT_KEYS = {
  duration: (book) => durationMinutes(book.duration),
  aveRating: (book) => (book.aveRating > 0 ? book.aveRating : null),
  seriesName: (book) => (book.seriesName ? `${book.seriesName} #${book.seriesSequence ?? ''}` : null),
};

export function sortKey(book, field) {
  return SORT_KEYS[field] ? SORT_KEYS[field](book) : book[field];
}

const isBlank = (value) => value == null || value === '';

/** Comparator for one column and direction. Books missing the value always collect at the end. */
export function compareBooks(field, dir) {
  return (a, b) => {
    const left = sortKey(a, field);
    const right = sortKey(b, field);

    // Blanks sink regardless of direction, rather than forming a block of empty rows at the top
    // whenever the direction is flipped.
    if (isBlank(left)) return isBlank(right) ? 0 : 1;
    if (isBlank(right)) return -1;

    const comparison =
      typeof left === 'number' && typeof right === 'number'
        ? left - right
        : collator.compare(String(left), String(right));

    return dir === 'asc' ? comparison : -comparison;
  };
}

const UNMARKED = { ß: 'ss', æ: 'ae', œ: 'oe', ø: 'o', ł: 'l', đ: 'd', ð: 'd', þ: 'th', ı: 'i' };

/**
 * Text as it is compared in a search: without case, accents or curled quotes, so that "nesbo" finds Nesbø
 * and an iPhone, which types ’ for ', finds "Ender's Game". Only the marks on Latin, Greek and Cyrillic
 * letters go: in other scripts, such as Hindi, they are vowels.
 */
export function searchable(text) {
  return text
    .toLowerCase()
    // Before the accents: NFKD makes a space and an accent of the one, and two single marks of the other.
    .replace(/´/g, "'")
    .replace(/″/g, '"')
    .normalize('NFKD')
    .replace(/([\p{Script=Latin}\p{Script=Greek}\p{Script=Cyrillic}])\p{M}+/gu, '$1')
    .normalize('NFC')
    .replace(/[ßæœøłđðþı]/g, (letter) => UNMARKED[letter])
    .replace(/[‘’‛ʼʻ′`]/g, "'")
    .replace(/[“”„‟]/g, '"');
}

// Worked out once for each book, not on every pause in typing.
const searchTexts = new WeakMap();

function searchText(book) {
  let texts = searchTexts.get(book);
  if (!texts) {
    texts = SEARCH_FIELDS.filter((field) => book[field]).map((field) => searchable(book[field]));
    searchTexts.set(book, texts);
  }
  return texts;
}

export function filterBooks(books, query) {
  const needle = searchable(query).trim();
  if (!needle) return books;

  return books.filter((book) => searchText(book).some((text) => text.includes(needle)));
}

/**
 * Where a sort files a book: the folders below the destination and the name of its file, in each folder
 * layout. Only for showing on a page. The backend names the real folders (BookNaming and PathSanitizer),
 * and also keeps to folders already there that mean the same and tells same-named books apart with
 * " (2)", which cannot be known here; these rules follow its own closely enough to recognize the result.
 */

/** The layouts by their wire values, the one that has always been first. */
export const FOLDER_LAYOUTS = [
  { value: 'bookNumber', label: 'Book number' },
  { value: 'bookNumberTitle', label: 'Number and title' },
  { value: 'seriesTitle', label: 'Series and title' },
  { value: 'authorTitle', label: 'Author and title' },
];

const DEFAULT_LAYOUT = FOLDER_LAYOUTS[0].value;
const MAX_SEGMENT_LENGTH = 200;

const PLACEHOLDERS = new Set(['unknown', 'n/a', 'na', 'none', 'null']);
const CONTRIBUTOR =
  /foreword|afterword|editor|contributor|adaptation|music|translator|introduction|preface|illustrator/i;
const NOT_AUTHORS = new Set(['the great courses', 'crystal lake publishing', 'crystal lake audio']);
const DEVICE_NAME = /^(con|prn|aux|nul|com[1-9]|lpt[1-9]) *(\.|$)/i;

/** Cut to what a file system takes as one name, counted in characters and in bytes, never through a character. */
function cutToSize(text) {
  const characters = [...text.slice(0, MAX_SEGMENT_LENGTH).replace(/[\uD800-\uDBFF]$/, '')];
  while (new TextEncoder().encode(characters.join('')).length > MAX_SEGMENT_LENGTH) characters.pop();
  return characters.join('');
}

const trimSegment = (text) => text.replace(/^[.\s]+|[.\s]+$/g, '');

/** A value as one folder or file name, or null when nothing usable is left of it. */
export function cleanSegment(value) {
  const cleaned = trimSegment(
    String(value ?? '')
      .replace(/[\u0000-\u001f\u007f-\u009f]/g, ' ')
      .replace(/[<>:"/\\|?*]/g, '')
      .replace(/\s+/g, ' ')
  );
  if (!cleaned || PLACEHOLDERS.has(cleaned.toLowerCase())) return null;

  const cut = trimSegment(cutToSize(cleaned));
  if (!cut) return null;
  return DEVICE_NAME.test(cut) ? `_${cut}` : cut;
}

/** The people who wrote a book: "Jane Doe, John Roe - translator" is by Jane Doe. */
export function bookAuthors({ author }) {
  const names = [];
  for (const part of (cleanSegment(author) ?? '').split(',')) {
    const [name, ...role] = part.trim().split(' - ');
    if (role.length > 0 && CONTRIBUTOR.test(role.join(' - '))) {
      if (names.length > 0) break;
      continue;
    }
    if (names.length > 0 && NOT_AUTHORS.has(name.trim().toLowerCase())) continue;
    if (name.trim()) names.push(name.trim());
  }

  return names.filter(
    (name, index) => names.findIndex((other) => other.toLowerCase() === name.toLowerCase()) === index
  );
}

/**
 * The rule of the backend's BookNaming (SequenceValueRegex), where a digit is one of any script. `(?<!\d…)` is
 * only for going on through a list: no comma between two numbers of "1,2,5" is a decimal one.
 */
const SEQUENCE_NUMBER = new RegExp(
  [
    String.raw`(?<=^|[\s#])(?<!\d\s*)[.,](\d+)`,
    String.raw`(?<!\d[\s.,]*)(?!4,5)(\d+),(5)(?![\d.,])`,
    String.raw`(\d+(?:\.\d+)?)(?:-(\d+(?:\.\d+)?)|\s*[-\u2013\u2014]\s*(\d+(?:\.\d+)?)(?!\p{L}|\d|\.\d))?`,
  ]
    .join('|')
    .replaceAll(String.raw`\d`, String.raw`\p{Nd}`),
  'gu'
);

/** What stands between the numbers of a list: "1, 2 and 3". */
const LIST_SEPARATOR = /^\s*(?:[,;&+]|[,;]?\s*(?:and|und|et|y|e))\s*$/i;

/**
 * The number or range a sequence starts with and those it lists after it, as `{ first, last }`; `last` is null
 * for a single number. A number after anything else is not one of the book's: "1 of 5", "1 - 22nd edition".
 */
export function sequenceNumbers(sequence) {
  const text = String(sequence ?? '').trim();
  const numbers = [];
  let end = 0;
  for (const match of text.matchAll(SEQUENCE_NUMBER)) {
    const [found, fraction, whole, half, first, last, spacedLast] = match;
    const after = match.index + found.length;
    const isListed = LIST_SEPARATOR.test(text.slice(end, match.index)) && !/^\p{L}/u.test(text.slice(after));
    if (numbers.length > 0 && !isListed) break;
    numbers.push({
      first: fraction ? `0.${fraction}` : whole ? `${whole}.${half}` : first,
      last: last ?? spacedLast ?? null,
    });
    end = after;
  }
  return numbers;
}

/** The number a book is filed under ("3", "2.5", "1-3"), or null when its sequence has none. */
export function seriesNumber(sequence) {
  const [number] = sequenceNumbers(sequence);
  return number ? [number.first, number.last].filter(Boolean).join('-') : null;
}

/** What the book's file and, outside the numbered layouts, its folder are called. */
function titleFolder(book) {
  const fileStem = String(book.filename ?? '').replace(/^.*[\\/]/, '').replace(/\.[^.]*$/, '');
  return [book.shortTitle, book.title, fileStem, book.asin].map(cleanSegment).find(Boolean) ?? 'Unknown';
}

/**
 * The folders a book is filed in, outermost first, as `{ name, numbered }`; `numbered` marks the one
 * that carries the book's place in its series.
 */
export function bookFolders(book, layout = DEFAULT_LAYOUT) {
  const author = { name: cleanSegment(bookAuthors(book).join(', ')) ?? 'Unknown', numbered: false };
  const title = titleFolder(book);
  const series = layout === 'authorTitle' ? null : cleanSegment(book.seriesName);
  if (!series) return [author, { name: title, numbered: false }];

  const number = seriesNumber(book.seriesSequence);
  const own =
    number && layout === 'bookNumber'
      ? { name: `Book ${number}`, numbered: true }
      : number && layout === 'bookNumberTitle'
        ? { name: cleanSegment(`Book ${number} - ${title}`), numbered: true }
        : { name: title, numbered: false };
  return [author, { name: series, numbered: false }, own];
}

// Vowels of Hebrew and Arabic, which are mostly left out, and what only chooses how a character looks or joins.
const OPTIONAL_MARK = /[\u0591-\u05c7\u0610-\u061a\u064b-\u065f\u0670\u06d6-\u06ed\ufe00-\ufe0f]|\p{Cf}/u;

/** The letters and digits, and what is no mere punctuation beside them, one character at a time as the backend does. */
function lettersAndDigits(text) {
  const isDigit = (char) => /\p{Nd}/u.test(char ?? '');
  let key = '';
  let followsLetter = false;
  for (let i = 0; i < text.length; i++) {
    const char = text[i];
    if (/[\p{L}\p{Nd}]/u.test(char) || (followsLetter && /[+#]/.test(char))) {
      key += char;
      followsLetter = true;
    } else if (followsLetter && /[\p{M}\p{Cf}]/u.test(char)) {
      if (!OPTIONAL_MARK.test(char)) key += char;
    } else {
      followsLetter = false;
      if (/[.\-\u2013\u2014]/.test(char) && isDigit(text[i - 1]) && isDigit(text[i + 1])) key += char === '.' ? '.' : '-';
    }
  }
  return key;
}

// Each character by itself: together, a Greek capital sigma would depend on where it stands.
const folded = (name) => Array.from(String(name ?? '').trim().normalize('NFC'), (char) => char.toLowerCase()).join('');

/** What two spellings of a name have in common, as the backend compares them (PathSanitizer.NormalizeComparisonKey). */
export const nameKey = (name) => lettersAndDigits(folded(name)) || folded(name);

/** The same for a series: "The Wheel of Time" is "Wheel of Time Series" (PathSanitizer.NormalizeSeriesKey). */
export const seriesKey = (name) => nameKey(folded(name).replace(/^(?:the|an?) /, '').replace(/ (?:series|saga|cycle)$/, ''));

/**
 * The books as the backend names them with the whole library at hand, in the order of `books`: by the full
 * title where books in one folder share a short one (SortPlanner.NameByFullTitles), and one spelling for each
 * author and series, the first in the library. A folder already in the destination can still be spelled otherwise.
 */
export function nameTogether(books, layout = DEFAULT_LAYOUT) {
  const authors = new Map();
  const series = new Map();
  const stems = new Map();
  const seen = new Set();
  const first = (map, key, value) => map.get(key) ?? (map.set(key, value), value);

  const named = books.map((book) => {
    const author = cleanSegment(bookAuthors(book).join(', ')) ?? 'Unknown';
    const authorKey = nameKey(author);
    const ownSeries = cleanSegment(book.seriesName);
    const key = `${authorKey}\0${layout === 'authorTitle' || !ownSeries ? '' : seriesKey(ownSeries)}`;
    const result = {
      ...book,
      author: first(authors, authorKey, author),
      seriesName: ownSeries && first(series, `${authorKey}\0${seriesKey(ownSeries)}`, ownSeries),
    };

    const isNumbered = ownSeries && seriesNumber(book.seriesSequence);
    if (isNumbered && (layout === 'bookNumber' || layout === 'bookNumberTitle')) return result;
    // A book listed twice, as for two accounts, is one book, whatever its other title.
    const id = String(book.asin || book.key || book.productID || '').trim().toLowerCase();
    if (id && seen.has(id)) return result;
    if (id) seen.add(id);
    const group = first(stems, `${key}\0${nameKey(titleFolder(book))}`, []);
    group.push(result);
    return result;
  });

  for (const group of stems.values()) {
    const titles = new Set(group.map(({ title }) => cleanSegment(title)).filter(Boolean).map(nameKey));
    if (titles.size < 2) continue;
    for (const book of group) if (cleanSegment(book.title)) book.shortTitle = book.title;
  }
  return named;
}

/** "Dennis E. Taylor/Bobiverse/Book 1": the book's folder, as the previews write it. */
export function bookFolderPath(book, layout) {
  return bookFolders(book, layout)
    .map(({ name }) => name)
    .join('/');
}

/** The name the book's audio file is given, without its extension. */
export function bookFileStem(book) {
  return titleFolder(book);
}

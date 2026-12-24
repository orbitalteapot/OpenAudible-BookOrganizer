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

/** The number a book is filed under ("3", "2.5", "1-3"), or null when its sequence has none. */
export function seriesNumber(sequence) {
  return /\d+(?:\.\d+)?(?:-\d+(?:\.\d+)?)?/.exec(String(sequence ?? ''))?.[0] ?? null;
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

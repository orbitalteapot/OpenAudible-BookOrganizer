import { bookAuthors, sequenceNumbers, seriesKey, seriesNumber } from '../../layout';
import { durationMinutes } from '../../format';
import { collator, compareBooks } from '../../sorting';

/**
 * Series numbered higher than this are numbered by something other than counting (a year, a catalog
 * number), and everything before such a number is not missing.
 */
const HIGHEST_COUNTED = 300;

export const SHELF_SORTS = {
  name: { label: 'Name', spoken: 'name', dir: 'asc', key: (shelf) => shelf.name },
  author: { label: 'Author', spoken: 'author', dir: 'asc', key: (shelf) => shelf.authors[0] },
  books: { label: 'Books', spoken: 'number of books', dir: 'desc', key: (shelf) => shelf.books.length },
  duration: { label: 'Duration', spoken: 'duration', dir: 'desc', key: (shelf) => shelf.minutes },
  missing: { label: 'Gaps', spoken: 'number of gaps', dir: 'desc', key: (shelf) => shelf.missingCount },
};

/** The whole numbers a book fills in its series: 3 for "3", 1 to 3 for "1-3", none for "2.5". */
function filledNumbers(book) {
  const numbers = [];
  for (const { first, last } of sequenceNumbers(book.seriesSequence)) {
    // Not `last` alone: "5-3" is no range, but its book does stand at 5.
    const to = Math.min(Math.max(Number(first), Number(last)), HIGHEST_COUNTED);
    for (let number = Math.ceil(Number(first)); number <= to; number++) numbers.push(number);
  }
  return numbers;
}

/** The runs of whole numbers nobody has, as `{ from, to }`, up to the highest one there is. */
function missingRuns(books) {
  const filled = new Set(books.flatMap(filledNumbers));
  const runs = [];
  for (let number = 1; number < Math.max(0, ...filled); number++) {
    if (filled.has(number)) continue;
    if (runs.at(-1)?.to === number - 1) runs.at(-1).to = number;
    else runs.push({ from: number, to: number });
  }
  return runs;
}

/** Where a book stands on its shelf. One without a number to count by goes after those that have one. */
function place(book) {
  const number = Number.parseFloat(seriesNumber(book.seriesSequence));
  return Number.isNaN(number) ? Infinity : number;
}

const byTitle = compareBooks('title', 'asc');
const byPlace = (a, b) => {
  const [left, right] = [place(a), place(b)];
  return left === right ? byTitle(a, b) : left - right;
};

const sumMinutes = (books) => books.reduce((sum, book) => sum + (durationMinutes(book.duration) ?? 0), 0);

function makeShelf(key, name, books) {
  const missing = missingRuns(books);
  return {
    key,
    name,
    books: [...books].sort(byPlace),
    authors: [...new Set(books.flatMap((book) => bookAuthors(book).slice(0, 1)))],
    minutes: sumMinutes(books),
    missing,
    missingCount: missing.reduce((sum, { from, to }) => sum + to - from + 1, 0),
  };
}

/**
 * The library as one shelf per series, and one more, `alone`, for the books in none. Books are grouped by
 * the series' name alone, since a series can have many authors, and under any spelling a sort takes for one.
 */
export function readShelves(books) {
  const series = new Map();
  const alone = [];
  for (const book of books) {
    const name = book.seriesName?.trim();
    if (!name) {
      alone.push(book);
      continue;
    }
    const key = seriesKey(name);
    if (!series.has(key)) series.set(key, { name, books: [] });
    series.get(key).books.push(book);
  }

  const byAuthor = compareBooks('author', 'asc');
  return {
    series: [...series].map(([key, { name, books: own }]) => makeShelf(key, name, own)),
    alone: alone.sort((a, b) => byAuthor(a, b) || byTitle(a, b)),
  };
}

/**
 * The shelves that hold any of `shown` (a Set of book indexes, or null for all of them), in order, the
 * books in no series last. What is missing is still told from the whole series: a book a filter hides
 * is not one the library lacks.
 */
export function arrangeShelves({ series, alone }, shown, sort) {
  const keep = (books) => (shown ? books.filter((book) => shown.has(book.index)) : books);
  const { key } = SHELF_SORTS[sort.field];
  const direction = sort.dir === 'asc' ? 1 : -1;

  const shelves = series
    .map((shelf) => ({ ...shelf, shown: keep(shelf.books) }))
    .filter((shelf) => shelf.shown.length > 0)
    .sort((a, b) => {
      const [left, right] = [key(a) ?? '', key(b) ?? ''];
      const compared = typeof left === 'number' ? left - right : collator.compare(left, right);
      return compared * direction || collator.compare(a.name, b.name);
    });

  const rest = keep(alone);
  return rest.length === 0
    ? shelves
    : [...shelves, { key: null, name: 'Not in a series', authors: [], shown: rest, books: alone, minutes: sumMinutes(alone), missing: [], missingCount: 0 }];
}

/** Sizes in pixels, which the layout below and the styles both go by. */
export const SPINE = { height: 196, gap: 3, min: 32, max: 128, unknown: 40 };
export const BOARD = 4;
export const HEADING_HEIGHT = 56;
/** Between two series on one board, and the least a series takes: room to say whose it is and what is missing. */
const SERIES_GAP = 40;
const SERIES_MIN = 312;
const ROW_GAP = 28;
const UNMEASURED_WIDTH = 1000;
const PIXELS_PER_HOUR = 3.4;

/** A spine as thick as the book is long, within what a title still fits on and a shelf still holds. */
export function spineWidth(book) {
  const minutes = durationMinutes(book.duration);
  if (minutes === null) return SPINE.unknown;
  return Math.round(Math.min(SPINE.max, Math.max(SPINE.min, (minutes / 60) * PIXELS_PER_HOUR)));
}

/**
 * A shelf's books and gaps, left to right. No gaps while a filter hides some of its books: two of them would
 * stand side by side with the hidden book's place between them, saying nothing about either.
 */
function shelfItems(shelf) {
  const items = [];
  const runs = shelf.shown.length === shelf.books.length ? [...shelf.missing] : [];
  for (const book of shelf.shown) {
    const at = place(book);
    while (runs.length > 0 && runs[0].from < at) {
      const run = runs.shift();
      // A novella between two missing books ("2.5") stands between them.
      if (run.to > at) runs.unshift({ from: Math.floor(at) + 1, to: run.to });
      items.push({ gap: { from: run.from, to: Math.min(run.to, Math.floor(at)) }, width: SPINE.min });
    }
    items.push({ book, width: spineWidth(book) });
  }
  // Those before a number further on in a list: "1, 5" stands at 1.
  for (const gap of runs) items.push({ gap, width: SPINE.min });
  return items;
}

/** The items cut into lines no wider than `width`, each `{ items, width }` with every item's `left` in it. */
function breakLines(items, width) {
  const lines = [];
  for (const item of items) {
    const line = lines.at(-1);
    const left = line ? line.width + SPINE.gap : 0;
    if (line && left + item.width <= width) {
      line.items.push({ ...item, left });
      line.width = left + item.width;
    } else {
      lines.push({ items: [{ ...item, left: 0 }], width: item.width });
    }
  }
  return lines;
}

/**
 * The shelves as a bookcase `width` pixels wide: `rows` down the page, each with where it starts (`top`),
 * its `height`, and the `groups` of spines standing on its board. Short series share a board; one too
 * long for it goes on on the next, where its heading is not repeated (`headed` is off).
 *
 * Every book gets a `position`, its place in the reading order of the whole page. `places[position]` says
 * which row it is in and where its middle is, which is what moving up or down needs.
 */
export function layOut(shelves, width) {
  // Some width before the first measurement: with no limit at all, every book would be drawn on one board.
  const room = width || UNMEASURED_WIDTH;
  const rows = [];
  const places = [];
  let top = 0;
  const startRow = (headed) => {
    const height = (headed ? HEADING_HEIGHT : 0) + SPINE.height + BOARD + ROW_GAP;
    rows.push({ top, height, headed, groups: [], used: 0 });
    top += height;
  };

  for (const shelf of shelves) {
    breakLines(shelfItems(shelf), room).forEach((line, index) => {
      const size = Math.min(room, Math.max(line.width, SERIES_MIN));
      const shared = rows.at(-1);
      // The books in no series are not one more series: they start on a board of their own.
      const fits = index === 0 && shelf.key !== null && shared && shared.used + SERIES_GAP + size <= room;
      if (!fits) startRow(index === 0);

      const row = rows.at(-1);
      const left = row.used > 0 ? row.used + SERIES_GAP : 0;
      row.used = left + size;
      const items = line.items.map((item) => {
        if (!item.book) return item;
        places.push({ row: rows.length - 1, middle: left + item.left + item.width / 2 });
        return { ...item, position: places.length - 1 };
      });
      row.groups.push({ shelf, left, width: size, items });
    });
  }

  return { rows, places, height: top };
}

/** The book above (`step` -1) or below (1) the one at `position`: the nearest in the next row that has one. */
export function besideRow({ rows, places }, position, step) {
  const { row, middle } = places[position];
  const distance = (candidate) => Math.abs(places[candidate].middle - middle);

  for (let next = row + step; rows[next]; next += step) {
    const candidates = positionsIn(rows[next]);
    if (candidates.length > 0) {
      return candidates.reduce((best, candidate) => (distance(candidate) < distance(best) ? candidate : best));
    }
  }
  return position;
}

/** The positions of the books in a row, in order. */
export function positionsIn(row) {
  return row.groups.flatMap(({ items }) => items.filter((item) => item.book).map((item) => item.position));
}

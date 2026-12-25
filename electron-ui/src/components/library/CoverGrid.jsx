import { memo, useCallback, useEffect, useLayoutEffect, useRef } from 'react';
import { useElementWidth, useVirtualRows } from '../../hooks';
import BookCover from '../ui/BookCover';
import useItemFocus, { useBothRefs } from './useItemFocus';
import { bookTitle, describeBook, isMissing, MissingIcon, SeriesLabel } from './bookFacts';

const GAP = 20;
const ROW_GAP = 24;
/** Under a cover: 8px, the title on up to two lines, the author and the series. */
const CAPTION_HEIGHT = 8 + 40 + 19 + 19;

/** How wide a cover should at least be. On a phone three fit side by side, and still show their lettering. */
function minimumCover(width) {
  return width < 480 ? 98 : 148;
}

const Cover = memo(function Cover({ book, position, count, missing, name, tabStop, onOpen }) {
  return (
    <li aria-setsize={count} aria-posinset={position + 1} className="min-w-0">
      <button
        type="button"
        data-item={position}
        tabIndex={tabStop ? 0 : -1}
        aria-haspopup="dialog"
        aria-label={name}
        onClick={() => onOpen(position)}
        className="group block w-full rounded-sm text-left focus-visible:outline-offset-4"
      >
        <span className="block transition-transform duration-150 group-hover:-translate-y-0.5">
          <BookCover book={book} />
        </span>
        <span className="mt-2 block" title={bookTitle(book)}>
          <span className="line-clamp-2 break-words text-sm font-medium text-fg">{bookTitle(book)}</span>
          <span className="flex items-center gap-1 text-xs text-fg-muted">
            <span className="one-line">{book.author}</span>
            {missing && <MissingIcon label={false} className="ml-auto text-fg-subtle" />}
          </span>
          <SeriesLabel book={book} className="text-xs text-fg-subtle" />
        </span>
      </button>
    </li>
  );
});

/**
 * The library as a wall of covers. Only the rows near the ones on screen are drawn. `onOpen` gets the
 * position of the book chosen; `resetKey` changes when the list is a new one, which starts at its top.
 */
export default function CoverGrid({ books, inSource, onOpen, resetKey, handleRef }) {
  const [gridRef, width] = useElementWidth();
  const gap = width < 480 ? 14 : GAP;
  const columns = Math.max(1, Math.floor((width + gap) / (minimumCover(width) + gap)));
  const coverWidth = Math.max(0, (width - gap * (columns - 1)) / columns);
  const rowHeight = Math.round(coverWidth) + CAPTION_HEIGHT + ROW_GAP;

  const { scrollRef, scrollToTop, revealRow, start, end, firstVisible, paddingTop, paddingBottom, lastVisible } =
    useVirtualRows({ count: Math.ceil(books.length / columns), rowHeight, overscan: 2 });

  useEffect(() => {
    scrollToTop();
  }, [resetKey, scrollToTop]);

  // A window made wider or narrower puts another number of books on a row. Without this the page stays
  // at the same height, which in a long library is hundreds of books from where the reader was.
  const topBook = useRef(0);
  const drawnColumns = useRef(columns);
  useLayoutEffect(() => {
    if (drawnColumns.current !== columns) {
      drawnColumns.current = columns;
      scrollRef.current.scrollTop = Math.floor(topBook.current / columns) * rowHeight;
    } else {
      topBook.current = firstVisible * columns;
    }
  });

  const reveal = useCallback((position) => revealRow(Math.floor(position / columns)), [revealRow, columns]);
  const { listRef, listProps, tabStop } = useItemFocus({
    count: books.length,
    first: firstVisible * columns,
    last: (lastVisible + 1) * columns - 1,
    move: (position, key) =>
      ({
        ArrowLeft: position - 1,
        ArrowRight: position + 1,
        // Up from the first row stays put rather than going to the first book, and likewise at the end.
        ArrowUp: position < columns ? position : position - columns,
        ArrowDown: position + columns < books.length ? position + columns : position,
      })[key],
    reveal,
    handleRef,
  });
  const ref = useBothRefs(scrollRef, listRef);

  const first = start * columns;
  const visible = books.slice(first, end * columns);

  // No scroll anchoring: rows drawn above the ones on screen make a browser undo the step up just taken.
  return (
    <div ref={ref} {...listProps} className="-mx-2 min-h-0 flex-1 overflow-y-auto px-2 [overflow-anchor:none] pt-2 focus-visible:outline-offset-[-2px]">
      <div ref={gridRef}>
        <ul
          aria-label="Audiobooks"
          className="grid"
          style={{
            gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`,
            gridAutoRows: rowHeight - ROW_GAP,
            columnGap: gap,
            rowGap: ROW_GAP,
            paddingTop,
            paddingBottom,
          }}
        >
          {visible.map((book, index) => (
            <Cover
              // By place in the list, not by anything of the book's: see LibraryTable.
              key={first + index}
              book={book}
              position={first + index}
              count={books.length}
              missing={isMissing(book, inSource)}
              name={describeBook(book, inSource)}
              tabStop={first + index === tabStop}
              onOpen={onOpen}
            />
          ))}
        </ul>
      </div>
    </div>
  );
}

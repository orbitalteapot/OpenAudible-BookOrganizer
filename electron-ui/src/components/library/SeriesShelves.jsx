import { memo, useCallback, useEffect, useMemo } from 'react';
import { clothStyle } from '../../cloth';
import { useElementWidth, useScrollView } from '../../hooks';
import { seriesNumber } from '../../layout';
import { pluralBooks } from '../../format';
import { besideRow, BOARD, HEADING_HEIGHT, layOut, positionsIn, SPINE } from './shelves';
import useItemFocus, { useBothRefs } from './useItemFocus';
import { bookTitle, describeBook, isMissing, MissingIcon } from './bookFacts';
import { formatHours } from './summary';

/** Drawn above and below the screen, to cover fast scrolls. */
const OVERSCAN = 600;
const TITLE_LINE = 17;
/** For a title too long for the one line a thin spine has: two smaller ones. */
const SMALL_TITLE_LINE = 14;
const ONE_LINE_LETTERS = 17;
/** What is left of a spine for its title, between the rule at the head and the number at the foot. */
const TITLE_LENGTH = SPINE.height - 72;

/** Words running down a spine, turned to face right as they are on English books. */
function Downwards({ length, width, className = '', children }) {
  return (
    <span className="relative block shrink-0" style={{ height: length, width }}>
      <span
        className={`absolute top-0 flex origin-top-left rotate-90 flex-col justify-center ${className}`}
        style={{ left: width, width: length, height: width }}
      >
        {children}
      </span>
    </span>
  );
}

/** A title as short as a spine wants it: "Frankenstein", not "Frankenstein; or, The Modern Prometheus". */
function spineTitle(book) {
  const title = book.shortTitle?.trim() || bookTitle(book);
  return /^(.{3,}?)\s*(?:[:;(]| [–—-] )/.exec(title)?.[1] ?? title;
}

const Spine = memo(function Spine({ book, position, width, withAuthor, missing, name, tabStop, onOpen }) {
  const number = seriesNumber(book.seriesSequence);
  const title = spineTitle(book);
  const lines = Math.max(1, Math.min(3, Math.floor((width - 12 - (withAuthor ? TITLE_LINE : 0)) / TITLE_LINE)));
  const small = lines === 1 && title.length > ONE_LINE_LETTERS;

  return (
    <button
      type="button"
      data-item={position}
      tabIndex={tabStop ? 0 : -1}
      aria-haspopup="dialog"
      aria-label={name}
      title={bookTitle(book)}
      onClick={() => onOpen(position)}
      className="cloth flex flex-col items-center rounded-sm transition-transform duration-150 hover:-translate-y-1 focus-visible:-translate-y-1"
      style={{ ...clothStyle(book), width, height: SPINE.height }}
    >
      {/* The band above the upper rule: empty, or the mark of a book that is not there yet. */}
      <span className="flex h-[18px] w-full shrink-0 items-center justify-center border-b border-foil/70 text-foil">
        {missing && <MissingIcon size={12} label={false} />}
      </span>
      <span className="mt-2 block">
        <Downwards length={TITLE_LENGTH} width={width - 4} className="text-left text-cloth-fg">
          <span
            className={`overflow-hidden break-words font-serif font-medium ${small ? 'text-2xs' : 'text-xs'}`}
            style={{
              display: '-webkit-box',
              WebkitBoxOrient: 'vertical',
              WebkitLineClamp: small ? 2 : lines,
              lineHeight: `${small ? SMALL_TITLE_LINE : TITLE_LINE}px`,
            }}
          >
            {title}
          </span>
          {withAuthor && width >= 46 && <span className="truncate text-2xs text-cloth-fg/80">{book.author}</span>}
        </Downwards>
      </span>
      <span
        className={`tabular mt-auto flex h-7 w-full items-center justify-center font-serif font-medium text-foil ${number?.length > 3 ? 'text-2xs' : 'text-sm'}`}
      >
        {number}
      </span>
      <span className="h-3 w-full shrink-0 border-t border-foil/70" />
    </button>
  );
});

/**
 * A number of the series that no book in the export has, or a run of them. It says no more than that: the
 * numbers are all there is to go by, not whether such an audiobook can be had.
 */
function Gap({ gap, width }) {
  const text = `${gap.from === gap.to ? gap.from : `${gap.from}–${gap.to}`} not in your library`;
  return (
    <span
      className="flex items-center justify-center rounded-sm border border-dashed border-line-strong/70"
      style={{ width, height: SPINE.height }}
    >
      <Downwards length={SPINE.height - 16} width={width - 4} className="text-center text-xs text-fg-subtle">
        <span className="tabular truncate">{text}</span>
      </Downwards>
    </span>
  );
}

/** Each name kept to itself: one written from right to left would take the words and numbers beside it along. */
function Authors({ authors }) {
  const [first, second] = authors;
  return (
    <>
      <bdi>{first}</bdi>
      {authors.length === 2 && (
        <>
          {' and '}
          <bdi>{second}</bdi>
        </>
      )}
      {authors.length > 2 && ` and ${(authors.length - 1).toLocaleString()} others`}
    </>
  );
}

/** What there is to know of a series at a glance: whose it is, how much of it there is, and what is not. */
function ShelfHeading({ shelf }) {
  const whole = shelf.shown.length === shelf.books.length;
  const facts = [
    whole
      ? pluralBooks(shelf.books.length)
      : `${shelf.shown.length.toLocaleString()} of ${pluralBooks(shelf.books.length)}`,
    whole && shelf.missingCount > 0 && `${shelf.missingCount.toLocaleString()} ${shelf.missingCount === 1 ? 'gap' : 'gaps'}`,
    shelf.minutes > 0 && formatHours(shelf.minutes),
  ].filter(Boolean);

  return (
    <div className="flex flex-col justify-end pb-2" style={{ height: HEADING_HEIGHT }}>
      <h2 className="title truncate text-lg" title={shelf.name}>
        {shelf.name}
      </h2>
      <p className="tabular truncate text-xs text-fg-muted">
        {shelf.authors.length > 0 && (
          <>
            <Authors authors={shelf.authors} />
            {' · '}
          </>
        )}
        {facts.join(' · ')}
      </p>
    </div>
  );
}

/** The rows that touch the part of the page between two heights. They are in order, so both ends are searched for. */
function rowsBetween(rows, from, to) {
  let low = 0;
  let high = rows.length;
  while (low < high) {
    const middle = (low + high) >> 1;
    if (rows[middle].top + rows[middle].height <= from) low = middle + 1;
    else high = middle;
  }
  let end = low;
  while (end < rows.length && rows[end].top < to) end++;
  return rows.slice(low, end);
}

/**
 * The library as a bookcase, each series together with its books in order and a gap where one is missing.
 * `shelves` comes from arrangeShelves; positions are in the order the books stand in, from the first
 * board down.
 */
export default function SeriesShelves({ shelves, inSource, onOpen, resetKey, handleRef }) {
  const [innerRef, width] = useElementWidth();
  const { scrollRef, scrollTop, viewportHeight, scrollToTop, reveal: revealBetween } = useScrollView();
  const layout = useMemo(() => layOut(shelves, width), [shelves, width]);

  useEffect(() => {
    scrollToTop();
  }, [resetKey, scrollToTop]);

  const reveal = useCallback(
    (position) => {
      const { top, height } = layout.rows[layout.places[position].row];
      revealBetween(top, top + height);
    },
    [layout, revealBetween]
  );

  const onScreen = rowsBetween(layout.rows, scrollTop, scrollTop + viewportHeight).flatMap(positionsIn);
  const { listRef, listProps, tabStop } = useItemFocus({
    count: layout.places.length,
    first: onScreen[0] ?? 0,
    last: onScreen.at(-1) ?? 0,
    move: (position, key) => {
      if (key === 'ArrowLeft') return position - 1;
      if (key === 'ArrowRight') return position + 1;
      return besideRow(layout, position, key === 'ArrowUp' ? -1 : 1);
    },
    reveal,
    handleRef,
  });
  const ref = useBothRefs(scrollRef, listRef);

  return (
    <div ref={ref} {...listProps} className="-mx-2 min-h-0 flex-1 overflow-y-auto px-2 focus-visible:outline-offset-[-2px]">
      <div ref={innerRef} className="relative" style={{ height: layout.height }}>
        {rowsBetween(layout.rows, scrollTop - OVERSCAN, scrollTop + viewportHeight + OVERSCAN).map(
          ({ groups, headed, top }) => (
            <div key={top} className="absolute inset-x-0" style={{ top }}>
              {groups.map(({ shelf, items, left, width: groupWidth }) => (
                <div key={left} className="absolute top-0" style={{ left, width: groupWidth }}>
                  {headed && <ShelfHeading shelf={shelf} />}
                  <ul aria-label={shelf.name} className="relative" style={{ height: SPINE.height }}>
                    {items.map((item) => (
                      <li key={item.left} className="absolute bottom-0" style={{ left: item.left }}>
                        {item.book ? (
                          <Spine
                            book={item.book}
                            position={item.position}
                            width={item.width}
                            withAuthor={shelf.key === null}
                            missing={isMissing(item.book, inSource)}
                            name={describeBook(item.book, inSource)}
                            tabStop={item.position === tabStop}
                            onOpen={onOpen}
                          />
                        ) : (
                          <Gap gap={item.gap} width={item.width} />
                        )}
                      </li>
                    ))}
                  </ul>
                </div>
              ))}
              {/* The board they all stand on. */}
              <div
                className="absolute inset-x-0 rounded-b-sm bg-line"
                style={{ top: (headed ? HEADING_HEIGHT : 0) + SPINE.height, height: BOARD }}
              />
            </div>
          )
        )}
      </div>
    </div>
  );
}

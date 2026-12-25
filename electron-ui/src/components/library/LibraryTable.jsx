import { memo, useEffect, useMemo } from 'react';
import { ArrowDown, ArrowUp } from 'lucide-react';
import { useElementWidth, useVirtualRows } from '../../hooks';
import { formatDuration } from '../../format';
import BookCover from '../ui/BookCover';
import { PANEL } from '../ui/Surface';
import useItemFocus, { useBothRefs } from './useItemFocus';
import { bookTitle, isMissing, MissingIcon, SeriesLabel } from './bookFacts';

const HEADER_HEIGHT = 40;
const ROW_HEIGHT = 44;
/** Below this width a row says the author and the series under the title, instead of in columns. */
const STACKED_BELOW = 560;
const STACKED_ROW_HEIGHT = 72;

/**
 * Column definitions, in priority order. `minTableWidth` is the width below which the column is
 * dropped, so a narrow window sheds detail instead of crushing every column into ellipses. What the
 * list is sorted by stays readable in the toolbar, whether or not it has a column.
 *
 * `share` is a column's part of the width that is left after those with a `width` in pixels.
 */
const COLUMNS = [
  { key: 'title', label: 'Title', share: 2.4, minTableWidth: 0 },
  { key: 'author', label: 'Author', share: 1.5, minTableWidth: STACKED_BELOW },
  { key: 'seriesName', label: 'Series', share: 1.4, minTableWidth: 720 },
  { key: 'narratedBy', label: 'Narrator', share: 1.4, minTableWidth: 940 },
  { key: 'duration', label: 'Duration', width: 104, minTableWidth: 0, align: 'right' },
  { key: 'aveRating', label: 'Rating', width: 88, minTableWidth: 1120, align: 'right' },
];

const NOTHING = '—';

function cellValue(book, key) {
  if (key === 'duration') return formatDuration(book.duration);
  if (key === 'aveRating') return book.aveRating > 0 ? book.aveRating.toFixed(1) : NOTHING;
  return book[key] || NOTHING;
}

/** The unabbreviated value, for the cell tooltip. */
function cellTitle(book, key, value) {
  if (key === 'seriesName') return [book.seriesName, book.seriesSequence && `#${book.seriesSequence}`].filter(Boolean).join(' ');
  if (key === 'duration') return book.duration || undefined;
  return value === NOTHING ? undefined : value;
}

/** The title with the book's cover, and in a stacked row what the missing columns would say. */
function TitleCell({ book, position, stacked, missing, tabStop, onOpen }) {
  return (
    <button
      type="button"
      data-item={position}
      tabIndex={tabStop ? 0 : -1}
      aria-haspopup="dialog"
      // The whole row opens the book for a pointer; this is the same for the keyboard and a screen reader.
      onClick={(event) => {
        event.stopPropagation();
        onOpen(position);
      }}
      className="flex h-full w-full items-center gap-3 pl-4 pr-2 text-left focus-visible:outline-offset-[-2px]"
    >
      <BookCover book={book} size={stacked ? 48 : 30} />
      <span className="min-w-0 flex-1">
        <span className="flex items-center gap-2">
          <span className="one-line font-medium text-fg">{bookTitle(book)}</span>
          {missing && <MissingIcon className="text-fg-subtle" />}
        </span>
        {stacked && (
          <>
            <span className="one-line block text-xs text-fg-muted">{book.author}</span>
            <SeriesLabel book={book} className="text-xs text-fg-subtle" />
          </>
        )}
      </span>
    </button>
  );
}

const Row = memo(function Row({ book, columns, position, height, stacked, missing, tabStop, onOpen }) {
  return (
    // +2: ARIA row indices are 1-based and the header occupies row 1.
    <tr
      aria-rowindex={position + 2}
      onClick={() => onOpen(position)}
      className="cursor-pointer border-b border-line/60 hover:bg-raised/50"
    >
      {columns.map(({ key, align }) => {
        const value = cellValue(book, key);

        return (
          <td
            key={key}
            title={cellTitle(book, key, value)}
            className={
              key === 'title' ? 'p-0' : `px-4 text-fg-muted ${align === 'right' ? 'tabular truncate text-right' : 'one-line'}`
            }
            style={{ height }}
          >
            {key === 'title' ? (
              <TitleCell book={book} position={position} stacked={stacked} missing={missing} tabStop={tabStop} onOpen={onOpen} />
            ) : key === 'seriesName' && book.seriesName ? (
              <SeriesLabel book={book} />
            ) : (
              value
            )}
          </td>
        );
      })}
    </tr>
  );
});

function SortIndicator({ active, direction }) {
  if (!active) return <span className="inline-block w-3.5" aria-hidden="true" />;
  const Icon = direction === 'asc' ? ArrowUp : ArrowDown;
  return <Icon size={13} className="shrink-0 text-accent" aria-hidden="true" />;
}

/**
 * The book list.
 *
 * A real <table> with <colgroup>: the column widths are declared once and shared by the header and
 * every row, so the two can no longer drift apart the way parallel flex widths did. Only the rows
 * near the viewport are rendered — see useVirtualRows — with spacer rows standing in for the rest,
 * which keeps a ten thousand book library scrolling at full speed.
 *
 * Because the DOM no longer holds a row per book, the row geometry has to be restated on the ARIA
 * layer: aria-rowcount on the table and aria-rowindex on each row, or assistive tech reports the
 * size of the window instead of the size of the library.
 */
export default function LibraryTable({ books, inSource, sortField, sortDir, onSort, onOpen, resetKey, handleRef }) {
  const [containerRef, containerWidth] = useElementWidth();
  // Not before the first measurement, when no width at all would look like a very narrow one.
  const stacked = containerWidth > 0 && containerWidth < STACKED_BELOW;
  const rowHeight = stacked ? STACKED_ROW_HEIGHT : ROW_HEIGHT;

  // Keyed on the set of visible columns rather than the raw width: a new array on every pixel of
  // resize — or worse, on every render — would defeat the memo on Row and reconcile every visible
  // row on every scroll frame.
  const visibleKeys = COLUMNS.filter((column) => containerWidth >= column.minTableWidth)
    .map((column) => column.key)
    .join(',');

  const columns = useMemo(
    () => COLUMNS.filter((column) => visibleKeys.split(',').includes(column.key)),
    [visibleKeys]
  );

  const { scrollRef, start, end, firstVisible, lastVisible, paddingTop, paddingBottom, scrollToTop, revealRow } =
    useVirtualRows({ count: books.length, rowHeight, headerHeight: HEADER_HEIGHT });

  const shares = columns.reduce((sum, { share = 0 }) => sum + share, 0);
  const shared = containerWidth - columns.reduce((sum, { width = 0 }) => sum + width, 0);
  // Title is given no width: it takes what the others leave, whether or not there is a scrollbar.
  const widthOf = ({ key, share, width }) => (key === 'title' ? undefined : width ?? Math.round((shared * share) / shares));

  // A new result set starts at the top. Without this, searching from halfway down leaves scrollTop
  // pointing past the end of a much shorter list: the window resolves to an empty slice and the
  // user is shown a blank table that then judders upwards.
  useEffect(() => {
    scrollToTop();
  }, [resetKey, scrollToTop]);

  const { listRef, listProps, tabStop } = useItemFocus({
    count: books.length,
    first: firstVisible,
    last: lastVisible,
    // Left and right are for scrolling and for a screen reader's own table commands.
    move: (position, key) => ({ ArrowUp: position - 1, ArrowDown: position + 1 })[key] ?? null,
    reveal: revealRow,
    handleRef,
  });
  const ref = useBothRefs(scrollRef, listRef);

  const visible = books.slice(start, end);

  return (
    <div
      ref={containerRef}
      className={`mb-4 flex min-h-0 flex-1 flex-col overflow-hidden sm:mb-6 ${PANEL}`}
    >
      {/* Positioned, so that the words for a screen reader in its rows scroll with them, not the page. */}
      <div ref={ref} {...listProps} className="relative min-h-0 flex-1 overflow-y-auto focus-visible:outline-offset-[-2px]">
        <table
          aria-label="Audiobooks"
          aria-rowcount={books.length + 1}
          className="w-full table-fixed border-collapse text-sm"
        >
          <colgroup>
            {columns.map((column) => (
              <col key={column.key} style={{ width: widthOf(column) }} />
            ))}
          </colgroup>

          <thead className="sticky top-0 z-10">
            <tr aria-rowindex={1}>
              {columns.map((column) => {
                const active = sortField === column.key;
                const nextDirection = active && sortDir === 'asc' ? 'descending' : 'ascending';

                return (
                  <th
                    key={column.key}
                    scope="col"
                    // Or every cell would be read with what its header's button does.
                    aria-label={column.label}
                    aria-sort={active ? (sortDir === 'asc' ? 'ascending' : 'descending') : 'none'}
                    className="border-b border-line bg-surface p-0 text-left font-medium"
                  >
                    <button
                      type="button"
                      onClick={() => onSort(column.key)}
                      // The visible label alone would leave a keyboard user with no idea what
                      // pressing it does, since the direction arrow is decorative.
                      aria-label={`${column.label}, sort ${nextDirection}`}
                      // The outline is drawn inside the button: outside it, the table's scroll
                      // container cut off its top edge, and the outer edge of the first and last columns.
                      className={[
                        'flex h-10 w-full items-center gap-1 px-4 text-xs transition-colors focus-visible:outline-offset-[-2px]',
                        column.align === 'right' ? 'justify-end' : '',
                        active ? 'text-fg' : 'text-fg-muted hover:text-fg',
                      ].join(' ')}
                    >
                      {/* Before the label where the values end at the right, so the two edges line up. */}
                      {column.align === 'right' && <SortIndicator active={active} direction={sortDir} />}
                      <span aria-hidden="true">{column.label}</span>
                      {column.align !== 'right' && <SortIndicator active={active} direction={sortDir} />}
                    </button>
                  </th>
                );
              })}
            </tr>
          </thead>

          <tbody>
            {/* role="presentation" so the spacers do not count themselves as rows. */}
            {paddingTop > 0 && (
              <tr role="presentation">
                <td colSpan={columns.length} style={{ height: paddingTop }} />
              </tr>
            )}

            {visible.map((book, index) => (
              <Row
                // Keyed by position in the list, not by anything from the book. A real export
                // repeats ASINs — a book bought twice, a re-issue kept beside the original — and
                // two rows sharing a key made React keep stale rows in the table instead of
                // replacing them: the list grew on every scroll and every re-sort, the scrollbar
                // described more content than existed, and row indices repeated. A development
                // build would have warned about it; the shipped build strips that warning.
                key={start + index}
                book={book}
                columns={columns}
                position={start + index}
                height={rowHeight}
                stacked={stacked}
                missing={isMissing(book, inSource)}
                tabStop={start + index === tabStop}
                onOpen={onOpen}
              />
            ))}

            {paddingBottom > 0 && (
              <tr role="presentation">
                <td colSpan={columns.length} style={{ height: paddingBottom }} />
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}

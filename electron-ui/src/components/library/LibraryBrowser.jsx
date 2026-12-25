import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { SearchX } from 'lucide-react';
import { useDebounced, useElementWidth, useLatest } from '../../hooks';
import { pluralBooks } from '../../format';
import { compareBooks, filterBooks, SORT_LABELS } from '../../sorting';
import Button from '../ui/Button';
import { EmptyState } from '../ui/Surface';
import { nameTogether, seriesKey } from '../../layout';
import BookDrawer from './BookDrawer';
import CoverGrid from './CoverGrid';
import { applicableFilters, applyFilters, countActive, NO_FILTERS, readFacets } from './facets';
import LibraryTable from './LibraryTable';
import LibraryToolbar from './LibraryToolbar';
import SeriesShelves from './SeriesShelves';
import { arrangeShelves, readShelves, SHELF_SORTS } from './shelves';
import useStoredView from './useStoredView';

/** The orders books can be put in. The newest, the latest bought and the best rated are what is looked for first. */
const BOOK_SORTS = [
  { value: 'title', label: 'Title' },
  { value: 'author', label: 'Author' },
  { value: 'seriesName', label: 'Series' },
  { value: 'narratedBy', label: 'Narrator' },
  { value: 'duration', label: 'Duration' },
  { value: 'aveRating', label: 'Rating', dir: 'desc' },
  { value: 'releaseDate', label: 'Release date', dir: 'desc' },
  { value: 'purchaseDate', label: 'Date bought', dir: 'desc' },
];

const SERIES_SORTS = Object.entries(SHELF_SORTS).map(([value, { label, dir }]) => ({ value, label, dir }));

const reversed = (sort) => ({ ...sort, dir: sort.dir === 'asc' ? 'desc' : 'asc' });

/** Whether the key press was meant for a field, where a "/" is a "/". */
const isTyping = (element) => Boolean(element?.closest?.('input, textarea, select, [contenteditable="true"]'));

/** "/" goes to the search field from anywhere on the page, unless a dialog is open over it. */
function useSearchShortcut(searchRef) {
  useEffect(() => {
    const handleKeyDown = (event) => {
      if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey || isTyping(event.target)) return;
      if (!searchRef.current || searchRef.current.closest('[data-app-content]')?.inert) return;
      event.preventDefault();
      searchRef.current.focus();
      searchRef.current.select();
    };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [searchRef]);
}

/**
 * The books themselves: finding them, three ways of looking at them, and the details of one. Mounted only
 * while there are books, so the search and filters start over with a different export.
 */
export default function LibraryBrowser({ books, inSource, settings, searchRef }) {
  const [ref, width] = useElementWidth();
  const [view, setView] = useStoredView();
  const [search, setSearch] = useState('');
  const [chosenFilters, setChosenFilters] = useState(NO_FILTERS);
  const [bookSort, setBookSort] = useState({ field: 'title', dir: 'asc' });
  const [shelfSort, setShelfSort] = useState({ field: 'name', dir: 'asc' });
  const query = useDebounced(search).trim();
  useSearchShortcut(searchRef);

  const isSeries = view === 'series';
  const sort = isSeries ? shelfSort : bookSort;
  const setSort = isSeries ? setShelfSort : setBookSort;
  const sorts = isSeries ? SERIES_SORTS : BOOK_SORTS;

  const facets = useMemo(() => readFacets(books), [books]);
  const filters = useMemo(
    () => applicableFilters(chosenFilters, facets, inSource),
    [chosenFilters, facets, inSource]
  );

  // Filtering and sorting are separate passes so that typing does not pay for a re-sort and
  // re-sorting does not pay for a re-filter.
  const filtered = useMemo(
    () => filterBooks(applyFilters(books, filters, facets, inSource), query),
    [books, filters, facets, inSource, query]
  );
  const rows = useMemo(
    () => (isSeries ? null : [...filtered].sort(compareBooks(bookSort.field, bookSort.dir))),
    [isSeries, filtered, bookSort]
  );

  const named = useMemo(() => nameTogether(books, settings.folderLayout), [books, settings.folderLayout]);

  const allShelves = useMemo(() => readShelves(books), [books]);
  const shelves = useMemo(() => {
    if (!isSeries) return null;
    const shown = filtered.length === books.length ? null : new Set(filtered.map((book) => book.index));
    return arrangeShelves(allShelves, shown, shelfSort);
  }, [isSeries, allShelves, filtered, books, shelfSort]);

  // The books in the order this view shows them, which the details page through.
  const inOrder = useMemo(() => rows ?? shelves.flatMap((shelf) => shelf.shown), [rows, shelves]);

  const narrowed = countActive(filters) > 0 || query !== '';
  const filterKey = JSON.stringify([view, query, filters, sort]);

  // The place of the open book in the list as it was when the details were opened: a sort that ends meanwhile
  // can take the book out of a filtered list, and must not put another one in front of whoever is reading.
  const [opened, setOpened] = useState(null);
  const latestOrder = useLatest(inOrder);
  const viewRef = useRef(null);
  // An export read again may have fewer books, or others in their places.
  const details = opened?.of === books ? opened : null;

  const handleOpen = useCallback(
    (position) => setOpened({ of: books, list: latestOrder.current, position }),
    [books, latestOrder]
  );
  const handleClose = () => {
    // Back to the book that was looked at last, wherever Next went on to from the one that was opened.
    // Once the page under the drawer can take focus again.
    const last = details.list[details.position];
    setOpened(null);
    setTimeout(() => {
      const at = latestOrder.current.indexOf(last);
      if (at >= 0) viewRef.current?.focusItem(at);
      else searchRef.current?.focus();
    });
  };

  const ownedInSeries = (book) =>
    allShelves.series.find(({ key }) => key === seriesKey(book.seriesName))?.books.length ?? 0;

  const handlePick = useCallback((key, value) => setChosenFilters((current) => ({ ...current, [key]: value })), []);
  const handleClear = () => {
    setChosenFilters(NO_FILTERS);
    setSearch('');
    // "Clear" itself goes with what it cleared.
    searchRef.current?.focus();
  };

  const handleSortField = useCallback(
    (field) => setSort({ field, dir: sorts.find(({ value }) => value === field).dir ?? 'asc' }),
    [setSort, sorts]
  );
  // A column's header turns the order round when it is already the one sorted by.
  const handleHeader = useCallback(
    (field) => setBookSort((current) => (current.field === field ? reversed(current) : { field, dir: 'asc' })),
    []
  );

  const found = `${filtered.length.toLocaleString()} of ${pluralBooks(books.length)}`;
  const announcement = [
    query
      ? filtered.length === 0
        ? `No books match ${query}`
        : `${found} match ${query}`
      : narrowed
        ? `${found} shown`
        : pluralBooks(books.length),
    `sorted by ${isSeries ? SHELF_SORTS[sort.field].spoken : SORT_LABELS[sort.field]}, ${sort.dir === 'asc' ? 'ascending' : 'descending'}`,
  ].join(', ');

  const common = { inSource, onOpen: handleOpen, resetKey: filterKey, handleRef: viewRef };

  return (
    <div ref={ref} className="flex flex-[1_0_auto] flex-col gap-3">
      <LibraryToolbar
        width={width}
        searchRef={searchRef}
        search={search}
        onSearch={setSearch}
        view={view}
        onView={setView}
        sorts={sorts}
        sort={sort}
        onSortField={handleSortField}
        onSortReverse={() => setSort(reversed)}
        facets={facets}
        filters={filters}
        inSource={inSource}
        onPick={handlePick}
        onClear={handleClear}
        shownCount={filtered.length}
        result={narrowed && filtered.length > 0 ? found : null}
      />

      {/*
        Always mounted, so it actually announces. A live region that appears at the same moment as
        its text is frequently missed: assistive tech has to be observing the node before the text
        lands in it.
      */}
      <p aria-live="polite" className="sr-only">
        {announcement}
      </p>

      {filtered.length === 0 ? (
        <EmptyState
          icon={SearchX}
          title="No books match"
          description={
            query && countActive(filters) > 0
              ? `Nothing with these filters has “${query}” in its title, author, series or narrator.`
              : query
                ? `No title, author, series or narrator has “${query}” in it.`
                : 'No book fits all of these filters.'
          }
        >
          <Button onClick={handleClear}>{countActive(filters) > 0 ? 'Clear search and filters' : 'Clear search'}</Button>
        </EmptyState>
      ) : (
        // As tall as the page has room for, but never so short that no book shows: then the page scrolls too.
        // At most half the window, or a phone on its side would have no strip left to scroll the page by.
        // The view is placed inside it, so that all its books do not count as the height it needs.
        // A finger that starts on the books scrolls them and not the page, so the page follows to show them all.
        <div
          className="relative min-h-[min(16rem,50vh)] flex-1"
          onScrollCapture={(event) => {
            if (event.target.scrollTop > 0) event.currentTarget.scrollIntoView?.({ block: 'nearest' });
          }}
        >
          <div className="absolute inset-0 flex flex-col">
            {isSeries ? (
              <SeriesShelves shelves={shelves} {...common} />
            ) : view === 'list' ? (
              <LibraryTable books={rows} sortField={sort.field} sortDir={sort.dir} onSort={handleHeader} {...common} />
            ) : (
              <CoverGrid books={rows} {...common} />
            )}
          </div>
        </div>
      )}

      <BookDrawer
        books={details?.list ?? inOrder}
        named={named}
        position={details?.position ?? null}
        onMove={(position) => setOpened({ ...details, position })}
        onClose={handleClose}
        returnFocusRef={searchRef}
        ownedInSeries={ownedInSeries}
        inSource={inSource}
        settings={settings}
      />
    </div>
  );
}

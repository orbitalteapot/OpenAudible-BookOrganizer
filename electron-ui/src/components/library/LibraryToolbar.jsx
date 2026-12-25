import { memo, useState } from 'react';
import { ArrowDownWideNarrow, ArrowUpNarrowWide, LayoutGrid, LibraryBig, List, Search, SlidersHorizontal } from 'lucide-react';
import { pluralBooks } from '../../format';
import Button from '../ui/Button';
import Dialog from '../ui/Dialog';
import { Field, TextInput } from '../ui/Field';
import { FilterChips } from '../ui/FilterChip';
import IconButton from '../ui/IconButton';
import SegmentedControl from '../ui/SegmentedControl';
import Select from '../ui/Select';
import { countActive, FACETS } from './facets';

export const VIEWS = [
  { value: 'covers', label: 'Covers', icon: LayoutGrid },
  { value: 'list', label: 'List', icon: List },
  { value: 'series', label: 'Series', icon: LibraryBig },
];

/** Which facets are worth offering: a library in one language has nothing to choose there. */
const offered = (facets) => FACETS.filter(({ key }) => facets[key].options.length > 1);

// Memoized because a large library has thousands of authors, each an <option>, and typing in the
// search field redraws the toolbar.
const FacetSelect = memo(function FacetSelect({ id, facet, options, value, onPick, className }) {
  return (
    <Select
      id={id}
      label={id ? undefined : facet.label}
      value={value}
      options={[
        { value: '', label: facet.any },
        ...options.map(({ value: name, count }) => ({ value: name, label: `${name} (${count.toLocaleString()})` })),
      ]}
      onChange={(next) => onPick(facet.key, next)}
      className={className}
    />
  );
});

function FileChips({ value, inSource, onPick, className }) {
  const downloaded = inSource.filter(Boolean).length;
  return (
    <FilterChips
      label="Downloaded"
      value={value}
      options={[
        { value: 'all', label: 'All', count: inSource.length },
        { value: 'downloaded', label: 'Downloaded', count: downloaded },
        { value: 'missing', label: 'Not downloaded', count: inSource.length - downloaded },
      ]}
      onChange={(next) => onPick('files', next)}
      className={className}
    />
  );
}

/** Every filter at once, for a window without room for them in the toolbar. They apply as they are chosen. */
function FiltersDialog({ open, onClose, facets, filters, inSource, onPick, onClear, shownCount }) {
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title="Filters"
      footer={
        <>
          <Button variant="ghost" onClick={onClear} disabledReason={countActive(filters) === 0 ? 'No filters are on.' : null}>
            Clear filters
          </Button>
          <Button variant="primary" onClick={onClose}>
            {shownCount === 0 ? 'No books match' : `Show ${pluralBooks(shownCount)}`}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-5">
        {inSource && <FileChips value={filters.files} inSource={inSource} onPick={onPick} className="flex-wrap" />}
        {offered(facets).map((facet) => (
          <Field key={facet.key} label={facet.label}>
            {(id) => (
              <FacetSelect
                id={id}
                facet={facet}
                options={facets[facet.key].options}
                value={filters[facet.key]}
                onPick={onPick}
              />
            )}
          </Field>
        ))}
      </div>
    </Dialog>
  );
}

/**
 * Finding a book: the search field, the order, the view and the filters. `width` is the room there is;
 * without enough for the filters they go behind one button, which says how many are on.
 *
 * `sorts` are the orders this view can be put in, as `{ value, label }`. `result` says how many books
 * are left, and is null when all of them are.
 */
export default function LibraryToolbar({
  width,
  searchRef,
  search,
  onSearch,
  view,
  onView,
  sorts,
  sort,
  onSortField,
  onSortReverse,
  facets,
  filters,
  inSource,
  onPick,
  onClear,
  shownCount,
  result,
}) {
  const [dialogOpen, setDialogOpen] = useState(false);
  const narrow = width > 0 && width < 560;
  const wide = width === 0 || width >= 940;
  const active = countActive(filters);
  const canFilter = inSource !== null || offered(facets).length > 0;

  const searchField = (
    <TextInput
      ref={searchRef}
      type="search"
      icon={Search}
      className="min-w-0 flex-1"
      placeholder={wide ? 'Search title, author, series or narrator' : 'Search'}
      title="Search (press / to jump here)"
      aria-label="Search books"
      aria-keyshortcuts="/"
      value={search}
      onChange={(event) => onSearch(event.target.value)}
    />
  );
  const order = (
    <div className={`flex gap-2 ${narrow ? 'min-w-0 flex-1' : ''}`}>
      <Select
        label="Sort by"
        value={sort.field}
        options={sorts}
        onChange={onSortField}
        className={narrow ? 'flex-1' : wide ? 'w-40' : 'w-36'}
      />
      <IconButton
        icon={sort.dir === 'asc' ? ArrowUpNarrowWide : ArrowDownWideNarrow}
        variant="secondary"
        label={sort.dir === 'asc' ? 'Ascending order. Change to descending' : 'Descending order. Change to ascending'}
        onClick={onSortReverse}
      />
    </div>
  );
  const views = <SegmentedControl label="View" value={view} options={VIEWS} onChange={onView} iconOnly={!wide} className="flex shrink-0" />;
  const filtersButton = canFilter && !wide && (
    <Button
      icon={SlidersHorizontal}
      aria-haspopup="dialog"
      className={active > 0 ? 'ring-1 ring-inset ring-accent' : ''}
      onClick={() => setDialogOpen(true)}
    >
      {active > 0 ? `Filters (${active})` : 'Filters'}
    </Button>
  );

  return (
    <div className="flex flex-col gap-3">
      {narrow ? (
        <>
          <div className="flex gap-2">
            {searchField}
            {filtersButton}
          </div>
          <div className="flex gap-2">
            {views}
            {order}
          </div>
        </>
      ) : (
        <div className="flex items-center gap-2">
          {searchField}
          {filtersButton}
          {order}
          {views}
        </div>
      )}

      {wide && canFilter && (
        <div className="flex items-center gap-4">
          {inSource && <FileChips value={filters.files} inSource={inSource} onPick={onPick} className="shrink-0" />}
          <div className="flex min-w-0 flex-1 gap-2">
            {offered(facets).map((facet) => (
              <FacetSelect
                key={facet.key}
                facet={facet}
                options={facets[facet.key].options}
                value={filters[facet.key]}
                onPick={onPick}
                className="max-w-64 flex-1"
              />
            ))}
          </div>
        </div>
      )}

      {result && (
        <div className="flex items-center gap-3">
          <p className="tabular text-sm text-fg-muted">{result}</p>
          <Button variant="ghost" className="-my-1" onClick={onClear}>
            {active > 0 && search.trim() ? 'Clear search and filters' : active > 0 ? 'Clear filters' : 'Clear search'}
          </Button>
        </div>
      )}

      <FiltersDialog
        open={dialogOpen && !wide}
        onClose={() => setDialogOpen(false)}
        facets={facets}
        filters={filters}
        inSource={inSource}
        onPick={onPick}
        onClear={onClear}
        shownCount={shownCount}
      />
    </div>
  );
}

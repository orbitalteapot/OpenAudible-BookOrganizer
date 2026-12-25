import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { bookFileStem, bookFolders, FOLDER_LAYOUTS, nameTogether, seriesNumber } from '../../layout';
import Button from '../ui/Button';
import Disclosure from '../ui/Disclosure';
import { Banner, Card } from '../ui/Surface';

/** Stands in until the library has a numbered series book of its own to show. */
const EXAMPLE_BOOK = {
  title: 'A Study in Scarlet',
  author: 'Arthur Conan Doyle',
  seriesName: 'Sherlock Holmes',
  seriesSequence: '1',
};

const LONGEST_EXAMPLE_NAME = 24;

/**
 * A book from the library to show the layouts with: one in a numbered series, since only those differ
 * between all four, and with names short enough to be read whole in the small trees. It is named for each
 * layout, by its value, as which books share a folder, and so need their full titles, differs with the layout.
 */
function pickExample(books) {
  const named = nameTogether(books, 'seriesTitle');
  // Only a book by the same author can make a difference, and naming a large library four times takes a while.
  const inEach = (index) => {
    const isAuthors = ({ author }) => author === named[index].author;
    const position = named.slice(0, index).filter(isAuthors).length;
    const authors = books.filter((_, other) => isAuthors(named[other]));
    return Object.fromEntries(FOLDER_LAYOUTS.map(({ value }) => [value, nameTogether(authors, value)[position]]));
  };
  let best = null;
  let bestLength = Infinity;

  for (const [index, book] of named.entries()) {
    if (!seriesNumber(book.seriesSequence)) continue;
    const folders = bookFolders(book, 'seriesTitle');
    if (folders.length < 3) continue;
    const length = Math.max(...folders.map(({ name }) => name.length));
    if (length <= LONGEST_EXAMPLE_NAME) return inEach(index);
    if (length < bestLength) {
      best = index;
      bestLength = length;
    }
  }
  return best === null ? Object.fromEntries(FOLDER_LAYOUTS.map(({ value }) => [value, EXAMPLE_BOOK])) : inEach(best);
}

/** The example's folders, one inside the other, with the file at the end. */
function PathTree({ folders, file }) {
  return (
    <span aria-hidden="true" className="mt-3 block space-y-1 text-xs">
      {[...folders, { name: file, isFile: true }].map(({ name, numbered, isFile }, depth) => (
        <span key={depth} className="flex items-center gap-2" style={{ paddingLeft: Math.max(0, depth - 1) * 14 }}>
          {depth > 0 && (
            <span className="-mt-3 h-3.5 w-2 shrink-0 rounded-bl-sm border-b border-l border-line-strong/60" />
          )}
          <span
            title={name}
            className={`one-line min-w-0 ${numbered ? 'font-medium text-brass' : isFile ? 'text-fg-subtle' : 'text-fg-muted'}`}
          >
            {name}
          </span>
        </span>
      ))}
    </span>
  );
}

/**
 * The four layouts as radio cards, each showing what becomes of the same book. A real radiogroup, as
 * SegmentedControl is: one Tab stop, and the arrows choose as they move, which costs nothing here because
 * no file moves before the next sort.
 */
function LayoutChoices({ value, example, disabled, describedBy, onChange }) {
  const buttonRefs = useRef([]);
  const id = useId();
  const current = Math.max(0, FOLDER_LAYOUTS.findIndex((layout) => layout.value === value));

  const choose = (index) => {
    const layout = FOLDER_LAYOUTS[index].value;
    if (!disabled && layout !== value) onChange(layout);
  };

  const handleKeyDown = (event) => {
    // The choice only moves when the backend answers, so an arrow before then would count from the old one.
    if (disabled) return;
    const last = FOLDER_LAYOUTS.length - 1;
    const moves = {
      ArrowRight: current === last ? 0 : current + 1,
      ArrowDown: current === last ? 0 : current + 1,
      ArrowLeft: current === 0 ? last : current - 1,
      ArrowUp: current === 0 ? last : current - 1,
      Home: 0,
      End: last,
    };
    if (!(event.key in moves)) return;
    event.preventDefault();
    choose(moves[event.key]);
    buttonRefs.current[moves[event.key]]?.focus();
  };

  return (
    <div
      role="radiogroup"
      aria-label="Folder layout"
      aria-describedby={describedBy}
      aria-disabled={disabled || undefined}
      onKeyDown={handleKeyDown}
      className="grid gap-2 sm:grid-cols-2"
    >
      {FOLDER_LAYOUTS.map((layout, index) => {
        const selected = index === current;
        const folders = bookFolders(example[layout.value], layout.value);
        const file = `${bookFileStem(example[layout.value])}.m4b`;
        const exampleId = `${id}-${layout.value}`;

        return (
          <button
            key={layout.value}
            ref={(element) => {
              buttonRefs.current[index] = element;
            }}
            type="button"
            role="radio"
            aria-checked={selected}
            aria-label={layout.label}
            aria-describedby={exampleId}
            aria-disabled={disabled || undefined}
            tabIndex={selected ? 0 : -1}
            onClick={() => choose(index)}
            className={[
              'flex min-w-0 flex-col rounded border p-3 text-left transition-colors duration-150',
              'aria-disabled:cursor-not-allowed',
              selected
                ? 'border-accent bg-accent/10 ring-1 ring-inset ring-accent'
                : 'border-line-strong hover:border-fg-subtle hover:bg-raised',
            ].join(' ')}
          >
            <span className={`text-sm text-fg ${selected ? 'font-semibold' : 'font-medium'}`}>{layout.label}</span>
            <PathTree folders={folders} file={file} />
            <span id={exampleId} className="sr-only">
              For example {[...folders.map(({ name }) => name), file].join(' / ')}
            </span>
          </button>
        );
      })}
    </div>
  );
}

/**
 * How the destination is laid out, chosen by looking at one of the person's own books in each layout.
 *
 * Changing it on a library that is already sorted moves every book in it at the next sort, which is said
 * as soon as it is chosen, with a preview (`onPreview`) to see it first. `runStarted` tells sorts apart:
 * the notice has done its work once one has started since. `previewed` is whether a preview of the
 * settings as they are now is on the page, which shows the moves themselves, and `previewing` whether one is
 * being made.
 */
export default function LayoutCard({ settings, update, saving, error, runActive, runStarted, books, previewed, previewing, onPreview }) {
  const example = useMemo(() => pickExample(books), [books]);
  const hintId = useId();
  const layout = settings.folderLayout;

  // The layout in force before it was first changed here, so going back to it takes the notice away.
  const [before, setBefore] = useState(null);
  useEffect(() => setBefore(null), [runStarted]);

  const choose = async (next) => {
    const refused = await update({ folderLayout: next });
    if (!refused) setBefore((earliest) => earliest ?? layout);
  };

  const changed = before !== null && before !== layout;

  return (
    <Card title="Folder layout" description="What the folders in your destination look like.">
      <div className="space-y-4">
        <LayoutChoices
          value={layout}
          example={example}
          disabled={saving}
          describedBy={hintId}
          onChange={choose}
        />

        {changed && !previewed && (
          <Banner
            tone="caution"
            actions={
              !runActive && (
                <Button loading={previewing} onClick={onPreview}>See what moves</Button>
              )
            }
          >
            Books you have already sorted will move into the new folders at the next sort. They are moved, not copied
            again, and choosing the old layout moves them back.
          </Banner>
        )}
        {error && <Banner tone="critical">{error}</Banner>}

        <div id={hintId} className="space-y-1 text-xs text-fg-subtle">
          <p>
            Books outside a series always go in Author / Title. A series book without a number gets a folder with its
            title.
          </p>
          {runActive && <p>Changes apply from the next sort.</p>}
        </div>

        <Disclosure summary="How books keep their folders">
          <div className="space-y-2 text-xs text-fg-subtle">
            <p>
              A small .openaudible-organizer file in the destination (hidden on macOS and Linux) records which book is in
              which folder, so each book keeps its folder, and moves with its files when its author, series, number or
              title changes, or when you choose another layout.
            </p>
            <p>
              Books an older version of this app left loose are moved into their own folders. A file is only ever moved
              or replaced when it is provably that book&apos;s copy; anything else stays where it is and is listed under
              Problems.
            </p>
          </div>
        </Disclosure>
      </div>
    </Card>
  );
}

import { useEffect, useLayoutEffect, useRef } from 'react';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { formatDuration } from '../../format';
import { bookFileStem, bookFolders } from '../../layout';
import BookCover from '../ui/BookCover';
import { Drawer } from '../ui/Dialog';
import IconButton from '../ui/IconButton';
import StatusDot from '../ui/StatusDot';
import { bookGenres, languageName } from './facets';
import { bookTitle, formatDate } from './bookFacts';
import { plainParagraphs } from './plainText';

function Section({ title, children }) {
  return (
    <section className="mt-6">
      <h3 className="mb-2 text-sm font-semibold text-fg">{title}</h3>
      {children}
    </section>
  );
}

function rating(book) {
  if (!(book.aveRating > 0)) return null;
  const count = book.ratingCount > 0 ? ` from ${book.ratingCount.toLocaleString()} rating${book.ratingCount === 1 ? '' : 's'}` : '';
  return `${book.aveRating.toFixed(1)} of 5${count}`;
}

function Facts({ book }) {
  const length = formatDuration(book.duration);
  const facts = [
    ['Narrated by', book.narratedBy],
    ['Duration', length !== '—' && length],
    ['Released', formatDate(book.releaseDate)],
    ['Rating', rating(book)],
    ['Publisher', book.publisher],
    ['Language', languageName(book.language)],
    ['Genre', bookGenres(book).join(', ')],
    ['Bought', formatDate(book.purchaseDate)],
  ].filter(([, value]) => value);

  return (
    <dl className="mt-6 grid grid-cols-[auto_minmax(0,1fr)] gap-x-5 gap-y-2 text-sm">
      {facts.map(([label, value]) => (
        <div key={label} className="contents">
          <dt className="text-fg-subtle">{label}</dt>
          <dd className="tabular break-words text-fg">{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/**
 * The book's audio file as the export names it. Some exports only say in the M4B and MP3 columns whether
 * there is one ("Yes"), which is no name.
 */
function audioFileOf(book) {
  return [book.m4B, book.mP3].find((value) => /\.\w{2,4}$/.test(String(value ?? '').trim())) ?? book.filename;
}

/** The folders a sort files the book in, one inside the other, down to its file. */
function FilingPath({ book, named, layout, destination }) {
  const extension = /\.\w{2,4}$/.exec(audioFileOf(book)?.trim() ?? '')?.[0] ?? '';
  const steps = [
    { name: destination || 'Destination folder' },
    ...bookFolders(named, layout),
    { name: `${bookFileStem(named)}${extension}`, file: true },
  ];

  return (
    <ol className="rounded border border-line bg-raised/50 px-3 py-2 text-xs">
      {steps.map(({ name, file, numbered }, depth) => (
        <li key={depth} className="flex items-start gap-2 py-0.5" style={{ paddingLeft: Math.max(0, depth - 1) * 14 }}>
          {depth > 0 && <span className="h-2.5 w-2 shrink-0 rounded-bl-sm border-b border-l border-line-strong/60" />}
          <span className={`min-w-0 break-words ${numbered ? 'font-medium text-brass' : file ? 'text-fg' : 'text-fg-muted'}`}>
            {name}
          </span>
        </li>
      ))}
    </ol>
  );
}

function SeriesLine({ book, ownedInSeries }) {
  if (!book.seriesName) return null;
  return (
    <p className="mt-2 text-sm text-fg-muted">
      {book.seriesSequence && (
        <>
          <span className="tabular font-medium text-brass">Book {book.seriesSequence}</span> in{' '}
        </>
      )}
      <span className="text-fg">{book.seriesName}</span>
      {ownedInSeries > 1 ? `, one of ${ownedInSeries.toLocaleString()} you have` : ', the only one you have'}
    </p>
  );
}

function Details({ book, named, inSource, settings, ownedInSeries }) {
  const paragraphs = plainParagraphs(book.description || book.summary);
  const file = audioFileOf(book);

  return (
    <>
      <BookCover book={book} size={208} className="mt-2" />
      <h2 className="title mt-5 break-words text-xl">{bookTitle(book)}</h2>
      {book.author && <p className="mt-1 text-base text-fg-muted">{book.author}</p>}
      <SeriesLine book={book} ownedInSeries={ownedInSeries} />

      <Facts book={book} />

      {paragraphs.length > 0 && (
        <Section title="About this book">
          <div className="space-y-3 break-words font-serif text-base text-fg-muted">
            {paragraphs.map((paragraph, index) => (
              <p key={index}>{paragraph}</p>
            ))}
          </div>
        </Section>
      )}

      <Section title="In your source folder">
        {inSource && (
          <p className="text-sm">
            {inSource[book.index] ? (
              <StatusDot tone="positive">Downloaded</StatusDot>
            ) : (
              <StatusDot tone="neutral">Not downloaded, so a sort skips it until it is</StatusDot>
            )}
          </p>
        )}
        <p className="mt-1 break-words text-xs text-fg-muted">{file ?? 'The export names no file for this book.'}</p>
      </Section>

      <Section title="Where a sort puts it">
        <FilingPath book={book} named={named} layout={settings.folderLayout} destination={settings.destinationPath} />
        <p className="mt-2 text-xs text-fg-subtle">
          A folder you already have can be spelled differently, or be taken by another book. Preview shows the exact one.
        </p>
      </Section>
    </>
  );
}

/**
 * Everything the library knows of one book, beside the list it was opened from. `books` is that list in
 * the order it is shown in, `position` the book's place in it (null when closed), and Next and Previous
 * go through it, as do the arrow keys. `named` has every book of the library by its index, as `nameTogether` names it.
 */
export default function BookDrawer({ books, named, position, onMove, onClose, returnFocusRef, ownedInSeries, inSource, settings }) {
  const open = position !== null;
  const book = open ? books[position] : null;
  const contentRef = useRef(null);
  const isFirst = position === 0;
  const isLast = position === books.length - 1;

  // The next book starts at its top, not as far down as the last one was read.
  useLayoutEffect(() => {
    if (contentRef.current) contentRef.current.parentElement.scrollTop = 0;
  }, [position]);

  useEffect(() => {
    if (!open) return undefined;
    const turnPage = (event) => {
      if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
      if (event.key === 'ArrowLeft' && !isFirst) onMove(position - 1);
      else if (event.key === 'ArrowRight' && !isLast) onMove(position + 1);
    };
    document.addEventListener('keydown', turnPage);
    return () => document.removeEventListener('keydown', turnPage);
  }, [open, position, isFirst, isLast, onMove]);

  const place = `${(position + 1).toLocaleString()} of ${books.length.toLocaleString()}`;

  return (
    <Drawer
      open={open}
      onClose={onClose}
      label={book ? `Details of ${bookTitle(book)}` : undefined}
      contentLabel="Book details"
      returnFocusRef={returnFocusRef}
      actions={
        <>
          <span className="tabular mr-auto pl-2 text-xs text-fg-subtle" aria-hidden="true">
            {place}
          </span>
          <IconButton
            icon={ChevronLeft}
            label="Previous book"
            disabledReason={isFirst ? 'This is the first book in the list.' : null}
            onClick={() => onMove(position - 1)}
          />
          <IconButton
            icon={ChevronRight}
            label="Next book"
            disabledReason={isLast ? 'This is the last book in the list.' : null}
            onClick={() => onMove(position + 1)}
          />
        </>
      }
    >
      {book && (
        <div ref={contentRef}>
          {/* Says which book the page turned to; the dialog's own name is only read when it opens. */}
          <p aria-live="polite" className="sr-only">
            {`${bookTitle(book)}, ${place}`}
          </p>
          <Details
            // A new book is new content, with nothing of the last one's state.
            key={book.index}
            book={book}
            named={named[book.index] ?? book}
            inSource={inSource}
            settings={settings}
            ownedInSeries={ownedInSeries(book)}
          />
        </div>
      )}
    </Drawer>
  );
}

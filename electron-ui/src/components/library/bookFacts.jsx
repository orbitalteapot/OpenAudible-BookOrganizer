import { CloudOff } from 'lucide-react';
import { formatDuration } from '../../format';

const DATE_FORMAT = new Intl.DateTimeFormat(undefined, { year: 'numeric', month: 'long', day: 'numeric' });

/** "January 14, 2010" in the reader's own way, or null for a date the export left out or got wrong. */
export function formatDate(value) {
  const date = new Date(value ?? '');
  // Year 1 is what an empty date becomes on its way through some exports.
  return Number.isNaN(date.getTime()) || date.getFullYear() < 1000 ? null : DATE_FORMAT.format(date);
}

export const bookTitle = (book) => book.title?.trim() || 'Untitled';

/** What a screen reader says for a book that is shown as a picture: the words a sighted reader sees on it. */
export function describeBook(book, inSource) {
  return [
    bookTitle(book),
    book.author,
    book.seriesName && [book.seriesName, book.seriesSequence].filter(Boolean).join(' '),
    formatDuration(book.duration) !== '—' && formatDuration(book.duration),
    isMissing(book, inSource) && 'not downloaded',
  ]
    .filter(Boolean)
    .join(', ');
}

/** The book has no file in the source folder. False too while that is not known. */
export const isMissing = (book, inSource) => inSource !== null && !inSource[book.index];

/** A series' name and the book's number in it, the number in brass. */
export function SeriesLabel({ book, className = '' }) {
  if (!book.seriesName) return null;
  return (
    <span className={`flex min-w-0 gap-1 ${className}`}>
      <span className="one-line">{book.seriesName}</span>
      {book.seriesSequence && (
        <span className="tabular max-w-[50%] shrink-0 truncate font-medium text-brass">#{book.seriesSequence}</span>
      )}
    </span>
  );
}

/** Marks a book that is in the export but not in the source folder. `label` is off where text says it already. */
export function MissingIcon({ size = 14, label = true, className = '' }) {
  return (
    <span className={`shrink-0 ${className}`} title="Not downloaded">
      <CloudOff size={size} aria-hidden="true" />
      {label && <span className="sr-only">Not downloaded</span>}
    </span>
  );
}

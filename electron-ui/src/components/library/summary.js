import { bookAuthors, seriesKey } from '../../layout';
import { durationMinutes } from '../../format';

/** "141 hours", "3 hours"; less than an hour is "45 minutes". */
export function formatHours(minutes) {
  if (minutes < 60) return `${minutes} minute${minutes === 1 ? '' : 's'}`;
  const hours = Math.round(minutes / 60);
  return `${hours.toLocaleString()} hour${hours === 1 ? '' : 's'}`;
}

/** "1 audiobook", "1,204 audiobooks". */
export function audiobooks(count) {
  return `${count.toLocaleString()} audiobook${count === 1 ? '' : 's'}`;
}

/**
 * The library in numbers, as one sentence in two parts: `count` ("46 audiobooks") and `rest` (" by 15
 * authors, with 11 series and 621 hours of listening"), which leaves out whatever the export does not say.
 */
export function summarizeLibrary(books) {
  const authors = new Set();
  const series = new Set();
  let minutes = 0;
  for (const book of books) {
    bookAuthors(book).forEach((author) => authors.add(author.toLowerCase()));
    if (book.seriesName?.trim()) series.add(seriesKey(book.seriesName));
    minutes += durationMinutes(book.duration) ?? 0;
  }

  const extras = [
    series.size > 0 && `${series.size.toLocaleString()} series`,
    minutes > 0 && `${formatHours(minutes)} of listening`,
  ].filter(Boolean);
  return {
    count: audiobooks(books.length),
    rest: [
      authors.size > 0 && ` by ${authors.size.toLocaleString()} author${authors.size === 1 ? '' : 's'}`,
      extras.length > 0 && `${authors.size > 0 ? ',' : ''} with ${extras.join(' and ')}`,
    ]
      .filter(Boolean)
      .join(''),
  };
}

import { useState, useSyncExternalStore } from 'react';
import { healthCheck } from '../../api';
import { clothStyle } from '../../cloth';
import { BACK_POLL_MS } from '../../hooks/useRetryWhenBack';

/**
 * Addresses the backend had no picture for. A cover scrolled out of a virtual list and back in is a
 * new element, and would ask, and be told no, every time.
 */
const missing = new Set();

/** Counts how often `missing` was forgotten, so that the covers on screen ask again as well. */
let look = 0;
const covers = new Set();

/**
 * Has every cover without a picture ask for it again: there is another source folder, or its drive is back.
 * The pictures already shown stay.
 */
export function lookForCoversAgain() {
  missing.clear();
  look++;
  covers.forEach((redraw) => redraw());
}

function subscribe(redraw) {
  covers.add(redraw);
  return () => covers.delete(redraw);
}

let answering = null;

/**
 * Whether the organizer is there at all, asked once for a screenful of covers. An image that fails does not
 * say why, and one that failed because the organizer was restarting has a picture after all.
 */
function isAnswering() {
  answering ??= healthCheck().finally(() => setTimeout(() => (answering = null), 1_000));
  return answering;
}

let returning = null;

/** Resolves once an organizer that was away answers again: one watch for all the covers that wait for it. */
function whenBack() {
  returning ??= new Promise((resolve) => {
    const look = async () => {
      if (await healthCheck()) {
        returning = null;
        resolve();
      } else {
        setTimeout(look, BACK_POLL_MS);
      }
    };
    setTimeout(look, BACK_POLL_MS);
  });
  return returning;
}

/** Room for the words on a cover, in hundredths of its width (cqw), clear of the hinge and the edge. */
const LINE_WIDTH = 78;

/** How wide Literata's letters are, as a share of the type's height: the widest of each group, measured. */
const LETTER_WIDTHS = [
  [/[ijl.,:!'’()]/, 0.35],
  [/[ftI1rszc]/, 0.52],
  [/[MW]/, 1.1],
  [/[mw]/, 0.98],
  [/\p{Lu}/u, 0.84],
];
const OTHER_LETTER_WIDTH = 0.67;

const letterWidth = (letter) => LETTER_WIDTHS.find(([letters]) => letters.test(letter))?.[1] ?? OTHER_LETTER_WIDTH;
const wordWidth = (word) => [...word].reduce((width, letter) => width + letterWidth(letter), 0);

/** The smallest a title is set. A word too long even for that is broken over two lines. */
const SMALLEST_TITLE = 6.5;

/** The title's type size: larger for a short one, and small enough for its longest word to stay whole. */
function titleSize(title) {
  const byLength = title.length <= 12 ? 14 : title.length <= 28 ? 11.5 : title.length <= 60 ? 9.5 : 8;
  const longestWord = Math.max(...title.split(/[\s-]+/).map(wordWidth), 1);
  return Math.max(SMALLEST_TITLE, Math.min(byLength, LINE_WIDTH / longestWord));
}

/** The number as stamped on a cover. "1", "2.5" and "1-3" fit; a list of ten numbers does not. */
function stampedNumber({ seriesSequence }) {
  const number = String(seriesSequence ?? '').trim();
  return number.length <= 5 ? number : '';
}

/** What is stamped on the cloth: the title, a foil rule, the author, and the number in its series. */
function Lettering({ title, author, number }) {
  return (
    <>
      <span className="cloth-words absolute inset-0 flex-col pb-[8cqw] pl-[14cqw] pr-[8cqw] pt-[11cqw]">
        <span
          // The padding is for the tails of the last line's letters, which the clamp would cut off.
          className="line-clamp-5 break-words pb-[0.14em] font-serif font-medium leading-[1.14] text-cloth-fg"
          style={{ fontSize: `${titleSize(title)}cqw` }}
        >
          {title}
        </span>
        <span className="mt-[4.5cqw] h-[max(1px,0.7cqw)] w-[16cqw] shrink-0 bg-foil" />
        <span className="mt-auto flex items-end justify-between gap-[4cqw] pt-[4cqw]">
          <span className="line-clamp-2 min-w-0 text-[6.4cqw] leading-[1.25] text-cloth-fg/90">{author}</span>
          {number && (
            <span className="tabular shrink-0 font-serif text-[11cqw] font-medium leading-none text-foil">
              {number}
            </span>
          )}
        </span>
      </span>
      <span className="cloth-initial absolute inset-0 items-center justify-center pl-[7cqw] font-serif text-[46cqw] font-medium leading-none text-foil">
        {number && number.length < 3 ? number : [...title.trim()][0]?.toUpperCase()}
      </span>
    </>
  );
}

/**
 * A book's cover: its picture when the backend has one, otherwise a cloth binding made from the
 * book's own details. The cloth is always there and the picture fades in over it, so nothing jumps or
 * flashes empty while a page of covers loads. Square, as audiobook covers are.
 *
 * `book` is one from the library (`coverUrl` says where its picture is). `size` is a width in pixels;
 * without one it fills its container.
 *
 * Decorative by default, since the title is nearly always beside it. Where it is not, pass the text to
 * read out as `alt`.
 */
export default function BookCover({ book, size, alt = '', className = '' }) {
  const currentLook = useSyncExternalStore(subscribe, () => look);
  const src = book.coverUrl && !missing.has(book.coverUrl) ? book.coverUrl : null;
  const [loaded, setLoaded] = useState(null);
  const [failed, setFailed] = useState(null);
  const title = book.title?.trim() || 'Untitled';
  const attempt = `${currentLook} ${src}`;
  const showsPicture = src !== null && failed !== attempt;

  const handleError = async () => {
    setFailed(attempt);
    if (await isAnswering()) {
      // An answer from before the source folder changed says nothing about the one there is now.
      if (look === currentLook) missing.add(src);
      return;
    }
    await whenBack();
    // Drawn again, which asks again, unless another book has taken this one's place meanwhile.
    setFailed((current) => (current === attempt ? null : current));
  };

  return (
    <span
      role={alt ? 'img' : undefined}
      aria-label={alt || undefined}
      aria-hidden={alt ? undefined : true}
      className={`cloth cloth-hinge block aspect-square shrink-0 select-none rounded-sm shadow-card ${size ? '' : 'w-full'} ${className}`}
      style={{ ...clothStyle(book), ...(size ? { width: size } : null) }}
    >
      <Lettering title={title} author={book.author} number={stampedNumber(book)} />
      {showsPicture && (
        <img
          // Keyed by address, so a cover reused for another book does not show the old picture meanwhile.
          key={src}
          src={src}
          alt=""
          loading="lazy"
          decoding="async"
          draggable={false}
          onLoad={() => setLoaded(src)}
          onError={handleError}
          className={`absolute inset-0 h-full w-full object-cover transition-opacity duration-200 ${loaded === src ? 'opacity-100' : 'opacity-0'}`}
        />
      )}
    </span>
  );
}

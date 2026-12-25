import { MARK } from './mark.mjs';

/**
 * The app's mark, in the current text color with the middle book in brass. Decorative, as the app's
 * name is always beside it.
 */
export default function Logo({ size = 24, className = '' }) {
  const { arch, books, shelf } = MARK;
  const [left, middle, right] = books;

  return (
    <svg
      width={size}
      height={size}
      viewBox={`0 0 ${MARK.size} ${MARK.size}`}
      className={`shrink-0 ${className}`}
      aria-hidden="true"
    >
      <path d={arch.d} fill="none" stroke="currentColor" strokeWidth={arch.width} />
      <rect {...left} fill="currentColor" />
      <rect {...middle} className="fill-brass" />
      <rect {...right} fill="currentColor" />
      <rect {...shelf} fill="currentColor" />
    </svg>
  );
}

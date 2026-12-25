/** How many cloths src/index.css defines (`--color-cloth-0` onwards). */
export const CLOTH_COUNT = 10;

/** FNV-1a: small, and spreads names that differ by a letter far apart. */
function hash(text) {
  let value = 0x811c9dc5;
  for (let i = 0; i < text.length; i++) {
    value ^= text.charCodeAt(i);
    value = Math.imul(value, 0x01000193);
  }
  return value >>> 0;
}

/**
 * Which cloth a book is bound in. A series shares one, as a publisher's set does, and an author's
 * other books share another; the same name always gets the same cloth, on every page and every launch.
 */
export function clothIndex({ seriesName, author, title } = {}) {
  const key = seriesName || author || title || '';
  return hash(key.trim().toLowerCase()) % CLOTH_COUNT;
}

/** The cloth as an inline style, for an element with the `cloth` class (see src/index.css). */
export function clothStyle(book) {
  return { backgroundColor: `rgb(var(--color-cloth-${clothIndex(book)}))` };
}

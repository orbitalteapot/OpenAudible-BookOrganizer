/**
 * The mark's geometry: headphones whose ear cups are books, standing on a shelf round a third. The one
 * drawing of it: Logo.jsx shows it in the app, and scripts/make-icons.js turns it into every icon file
 * (which is why this is an .mjs file: Node loads it too).
 *
 * `BOOKS` are the left ear cup, the book between, and the right ear cup.
 */
export const MARK = {
  size: 24,
  arch: { d: 'M5 12.5V10.5a7 7 0 0 1 14 0v2', width: 2.2 },
  books: [
    { x: 2.5, y: 11.5, width: 5, height: 8, rx: 0.7 },
    { x: 9.75, y: 9, width: 4.5, height: 10.5, rx: 0.7 },
    { x: 16.5, y: 11.5, width: 5, height: 8, rx: 0.7 },
  ],
  shelf: { x: 1.5, y: 20.5, width: 21, height: 1.8, rx: 0.6 },
};

/** The bands across the spines, cut out of the books. Only for sizes at which they are more than dirt. */
export const BANDS = [
  { x: 2.5, y: 13.4, width: 5, height: 0.55 },
  { x: 9.75, y: 10.9, width: 4.5, height: 0.55 },
  { x: 16.5, y: 13.4, width: 5, height: 0.55 },
];

/** The same mark on a 16-pixel grid with every edge on a whole pixel, for icons of 16 and 32 pixels. */
export const SMALL_MARK = {
  size: 16,
  arch: { d: 'M3 8.5V7a5 5 0 0 1 10 0v1.5', width: 2 },
  books: [
    { x: 1, y: 8, width: 4, height: 5 },
    { x: 6, y: 6, width: 4, height: 7 },
    { x: 11, y: 8, width: 4, height: 5 },
  ],
  shelf: { x: 0, y: 14, width: 16, height: 1 },
};

/** And once more with room round it, for the 16 and 32 pixel icons that have a tile behind the mark. */
export const SMALL_MARK_ON_TILE = {
  size: 16,
  arch: { d: 'M3.5 8.5V7.5a4.5 4.5 0 0 1 9 0v1', width: 1.5 },
  books: [
    { x: 2, y: 8, width: 3, height: 4 },
    { x: 7, y: 6, width: 2, height: 6 },
    { x: 11, y: 8, width: 3, height: 4 },
  ],
  shelf: { x: 2, y: 13, width: 12, height: 1 },
};

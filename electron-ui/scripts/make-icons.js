/**
 * Draws every icon the app uses from the mark in src/brand/mark.mjs. The files are checked in; run this
 * only after changing the mark or a color below.
 *
 * Usage: npm run icons
 *
 * - build/icon.png, build/icon.ico, build/icon.icns, build/icons/*.png: what electron-builder puts on
 *   the installers and the installed app (Windows, macOS and Linux in turn).
 * - electron/assets/icon.png: the window's icon in the taskbar on Linux, and in development.
 * - electron/assets/trayTemplate.png / @2x: black on transparent. macOS treats a name ending in
 *   "Template" as a template image and recolors it for a light or dark menu bar.
 * - electron/assets/tray.png / @2x: the mark in the dark theme's accent, which reads on both light and
 *   dark taskbars (Windows and Linux do not recolor tray icons).
 * - public/favicon.svg, public/apple-touch-icon.png: the browser tab, and a phone's home screen.
 */
const fs = require('fs');
const path = require('path');
const sharp = require('sharp');

const ROOT = path.resolve(__dirname, '..');

// The palette's own colors (src/index.css), here as the fixed values an image file needs.
const GREEN = '#14523e';
const CREAM = '#f5eede';
const BRASS = '#e3b45a';
const LAMP = '#3fae82';
const BLACK = '#000';

/** The tile's corner radius as a part of its width. macOS has its own shape, see macTile. */
const TILE_RADIUS = 0.21;

/** How much of the tile the mark spans. */
const MARK_ON_TILE = 0.77;

const rect = ({ x, y, width, height, rx = 0 }, fill) =>
  `<rect x="${x}" y="${y}" width="${width}" height="${height}" rx="${rx}" fill="${fill}"/>`;

function drawMark({ arch, books, shelf }, { ink, middle, bands = [], ground }) {
  const [left, between, right] = books;
  return [
    `<path d="${arch.d}" fill="none" stroke="${ink}" stroke-width="${arch.width}"/>`,
    rect(left, ink),
    rect(between, middle),
    rect(right, ink),
    rect(shelf, ink),
    ...bands.map((band) => rect(band, ground)),
  ].join('');
}

const svg = (size, body) =>
  `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${size} ${size}">${body}</svg>`;

async function main() {
  const { MARK, BANDS, SMALL_MARK, SMALL_MARK_ON_TILE } = await import('../src/brand/mark.mjs');
  const onTile = { ink: CREAM, middle: BRASS, ground: GREEN };

  /** The mark on its green tile. `inset` is the empty margin round the tile, in parts of the width. */
  const tile = ({ radius = TILE_RADIUS, inset = 0 } = {}) => {
    const size = 100;
    const side = size * (1 - inset * 2);
    const scale = (side * MARK_ON_TILE) / MARK.size;
    // Centered by eye, not by its box: the headband is lighter than the shelf, so the box sits low.
    const offset = (size - MARK.size * scale) / 2;
    return svg(
      size,
      rect({ x: size * inset, y: size * inset, width: side, height: side, rx: side * radius }, GREEN) +
        `<g transform="translate(${offset} ${offset - side * 0.012}) scale(${scale})">` +
        drawMark(MARK, { ...onTile, bands: BANDS }) +
        '</g>'
    );
  };
  const smallTile = svg(
    SMALL_MARK_ON_TILE.size,
    rect({ x: 0, y: 0, width: 16, height: 16, rx: 3 }, GREEN) + drawMark(SMALL_MARK_ON_TILE, onTile)
  );
  // The size and corner Apple's icon grid gives an app's tile: 824 of 1024 pixels.
  const macTile = tile({ inset: 100 / 1024, radius: 0.225 });
  const tray = (color) => svg(SMALL_MARK.size, drawMark(SMALL_MARK, { ink: color, middle: color }));

  // Rasterized at the final size, not scaled down from a large one, so straight edges stay sharp.
  const png = (drawing, size) => {
    const viewBox = Number(/viewBox="0 0 (\d+)/.exec(drawing)[1]);
    return sharp(Buffer.from(drawing), { density: (72 * size) / viewBox })
      .resize(size, size)
      .png({ compressionLevel: 9 })
      .toBuffer();
  };
  const appIcon = (size) => png(size <= 32 ? smallTile : tile(), size);

  write('build/icon.png', await appIcon(1024));
  for (const size of [16, 24, 32, 48, 64, 128, 256, 512]) {
    write(`build/icons/${size}x${size}.png`, await appIcon(size));
  }
  write('build/icon.ico', await encodeIco([16, 24, 32, 48, 64, 128, 256], appIcon));
  write('build/icon.icns', await encodeIcns((size) => png(size <= 32 ? smallTile : macTile, size)));

  write('electron/assets/icon.png', await appIcon(512));
  for (const [suffix, size] of [['', 16], ['@2x', 32]]) {
    write(`electron/assets/trayTemplate${suffix}.png`, await png(tray(BLACK), size));
    write(`electron/assets/tray${suffix}.png`, await png(tray(LAMP), size));
  }

  write('public/favicon.svg', `${smallTile}\n`);
  // Square and full: iOS rounds the corners itself, and shows black where the image is transparent.
  write('public/apple-touch-icon.png', await png(tile({ radius: 0 }), 180));
}

function write(file, contents) {
  const target = path.join(ROOT, file);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  fs.writeFileSync(target, contents);
  console.log(`Wrote ${file}`);
}

/**
 * A Windows icon. The large size is a PNG inside the file and the rest are plain bitmaps, which is what
 * Windows itself ships: some of the shell and the installer read only bitmaps at the small sizes.
 */
async function encodeIco(sizes, render) {
  const images = [];
  for (const size of sizes) {
    const image = await render(size);
    images.push({ size, data: size >= 256 ? image : await encodeBitmap(image, size) });
  }

  const directory = Buffer.alloc(6 + images.length * 16);
  directory.writeUInt16LE(1, 2); // an icon, not a cursor
  directory.writeUInt16LE(images.length, 4);
  let offset = directory.length;
  images.forEach(({ size, data }, index) => {
    const at = 6 + index * 16;
    directory[at] = directory[at + 1] = size % 256; // 256 is written as 0
    directory.writeUInt16LE(1, at + 4); // color planes
    directory.writeUInt16LE(32, at + 6); // bits per pixel
    directory.writeUInt32LE(data.length, at + 8);
    directory.writeUInt32LE(offset, at + 12);
    offset += data.length;
  });
  return Buffer.concat([directory, ...images.map(({ data }) => data)]);
}

/** A bitmap as icons hold them: no file header, rows from the bottom up, and a (here empty) mask after. */
async function encodeBitmap(image, size) {
  const rgba = await sharp(image).ensureAlpha().raw().toBuffer();
  const header = Buffer.alloc(40);
  header.writeUInt32LE(40, 0);
  header.writeInt32LE(size, 4);
  header.writeInt32LE(size * 2, 8); // the picture and the mask
  header.writeUInt16LE(1, 12);
  header.writeUInt16LE(32, 14);

  const pixels = Buffer.alloc(size * size * 4);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const from = ((size - 1 - y) * size + x) * 4;
      const to = (y * size + x) * 4;
      pixels[to] = rgba[from + 2];
      pixels[to + 1] = rgba[from + 1];
      pixels[to + 2] = rgba[from];
      pixels[to + 3] = rgba[from + 3];
    }
  }
  // One bit per pixel, rows padded to four bytes. All zero: the alpha channel says what shows.
  const mask = Buffer.alloc(Math.ceil(size / 32) * 4 * size);
  return Buffer.concat([header, pixels, mask]);
}

/** A macOS icon: PNGs under Apple's names for each size, the @2x ones included. */
async function encodeIcns(render) {
  const TYPES = { ic11: 32, ic12: 64, ic07: 128, ic13: 256, ic08: 256, ic14: 512, ic09: 512, ic10: 1024 };
  const entries = [];
  for (const [type, size] of Object.entries(TYPES)) {
    const data = await render(size);
    const header = Buffer.alloc(8);
    header.write(type, 'ascii');
    header.writeUInt32BE(data.length + 8, 4);
    entries.push(header, data);
  }
  const body = Buffer.concat(entries);
  const header = Buffer.alloc(8);
  header.write('icns', 'ascii');
  header.writeUInt32BE(body.length + 8, 4);
  return Buffer.concat([header, body]);
}

main();

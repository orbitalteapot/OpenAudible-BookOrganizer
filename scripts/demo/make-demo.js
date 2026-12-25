/**
 * Makes a demo OpenAudible library: what OpenAudible would leave on disk for the made-up owner of the
 * books in books.js. For trying the app out, and for the pictures in the README (scripts/screenshots).
 *
 * Usage: node scripts/demo/make-demo.js <folder> [--full-size] [--no-covers]
 *   --full-size   audio files as large as real ones. They take next to no room, being empty but for
 *                 their first bytes, but a sort copies them in full: some 10 GB.
 *   --no-covers   leaves out the covers, and with them the need for Playwright
 *
 * In the folder, which must be new or empty:
 *   books.csv, books.json   the library's export, in both of the formats OpenAudible has
 *   books/                  a second of silence per book, .m4b or .mp3, and a PDF for some
 *   art/                    the covers, drawn by covers.js
 *
 * The same files come out every time. The covers need "npm ci" run in electron-ui, for the typefaces, and
 * Playwright with its Chromium.
 */
const fs = require('fs');
const path = require('path');
const { parseArgs } = require('util');
const BOOKS = require('./books');
const { renderCovers } = require('./covers');

/** A second of silence as an M4B, the smallest file players take for an audiobook. */
const SILENT_M4B = Buffer.from(
  'AAAAHGZ0eXBNNEEgAAACAE00QSBpc29taXNvMgAAAtZtb292AAAAbG12aGQAAAAAAAAAAAAAAAAAAAPoAAAD6AABAAABAAAAAAAAAAAAAAAAAQAAAAAA' +
    'AAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAACJXRyYWsAAABcdGtoZAAAAAMAAAAAAAAAAAAA' +
    'AAEAAAAAAAAD6AAAAAAAAAAAAAAAAQEAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAACRlZHRzAAAAHGVsc3QA' +
    'AAAAAAAAAQAAA+gAAAQAAAEAAAAAAZ1tZGlhAAAAIG1kaGQAAAAAAAAAAAAAAAAAAFYiAABaIlXEAAAAAAAtaGRscgAAAAAAAAAAc291bgAAAAAAAAAA' +
    'AAAAAFNvdW5kSGFuZGxlcgAAAAFIbWluZgAAABBzbWhkAAAAAAAAAAAAAAAkZGluZgAAABxkcmVmAAAAAAAAAAEAAAAMdXJsIAAAAAEAAAEMc3RibAAA' +
    'AGpzdHNkAAAAAAAAAAEAAABabXA0YQAAAAAAAAABAAAAAAAAAAAAAQAQAAAAAFYiAAAAAAA2ZXNkcwAAAAADgICAJQABAASAgIAXQBUAAAAAAD6AAAAC' +
    'vwWAgIAFE4hW5QAGgICAAQIAAAAgc3R0cwAAAAAAAAACAAAAFgAABAAAAAABAAACIgAAABxzdHNjAAAAAAAAAAEAAAABAAAAFwAAAAEAAAAUc3RzegAA' +
    'AAAAAAAEAAAAFwAAABRzdGNvAAAAAAAAAAEAAAMCAAAAGnNncGQBAAAAcm9sbAAAAAIAAAAB//8AAAAcc2JncAAAAAByb2xsAAAAAQAAABcAAAABAAAA' +
    'PXVkdGEAAAA1bWV0YQAAAAAAAAAhaGRscgAAAAAAAAAAbWRpcmFwcGwAAAAAAAAAAAAAAAAIaWxzdAAAAAhmcmVlAAAAZG1kYXQBGCAHARggBwEYIAcB' +
    'GCAHARggBwEYIAcBGCAHARggBwEYIAcBGCAHARggBwEYIAcBGCAHARggBwEYIAcBGCAHARggBwEYIAcBGCAHARggBwEYIAcBGCAHARggBw==',
  'base64'
);

/** An hour at the 64 kbit/s most audiobooks come in. */
const BYTES_PER_HOUR = 28_800_000;

const minutes = ({ duration }) => {
  const [hours, rest] = duration.split(':').map(Number);
  return hours * 60 + rest;
};

/**
 * The columns of the exports: what the CSV calls each, its key in the JSON, and its value. The names are
 * the ones AudioFileSorter reads (AudiobookMap and LibraryReader).
 */
const COLUMNS = [
  ['Key', 'key', (book) => book.asin],
  ['Title', 'title', (book) => book.title],
  ['Author', 'author', (book) => book.author],
  ['Narrated By', 'narrated_by', (book) => book.narrator],
  ['Purchase Date', 'purchase_date', (book) => book.purchased],
  ['Duration', 'duration', (book) => `${book.duration.padStart(5, '0')}:00`],
  ['Release Date', 'release_date', (book) => book.released],
  ['Genre', 'genre', (book) => book.genre],
  ['Series Name', 'series_name', (book) => book.series],
  ['Series Sequence', 'series_sequence', (book) => book.number && String(book.number)],
  ['Product ID', 'product_id', (book) => book.asin],
  ['ASIN', 'asin', (book) => book.asin],
  ['Description', 'description', (book) => `<p>${book.description}</p>`],
  ['Publisher', 'publisher', (book) => book.publisher],
  ['Short Title', 'title_short', (book) => book.title],
  ['File name', 'filename', (book) => book.fileName],
  ['Abridged', 'abridged', () => 'unabridged'],
  ['Language', 'language', (book) => book.language],
  ['File Paths', 'file_paths', (book) => (book.missing ? null : filesOf(book).join('|'))],
  ['Image', 'image', (book) => (book.cover ? `${book.fileName}.jpg` : null)],
  ['M4B', 'm4b', (book) => (book.format === 'm4b' && !book.missing ? `${book.fileName}.m4b` : null)],
  ['MP3', 'mp3', (book) => (book.format === 'mp3' && !book.missing ? `${book.fileName}.mp3` : null)],
  ['PDF', 'pdf', (book) => (book.pdf && !book.missing ? `${book.fileName}.pdf` : null)],
];

const filesOf = (book) => [`${book.fileName}.${book.format}`, ...(book.pdf ? [`${book.fileName}.pdf`] : [])];

function toCsv(books) {
  const cell = (value) => (/[",\n]/.test(value ?? '') ? `"${value.replace(/"/g, '""')}"` : (value ?? ''));
  const rows = [COLUMNS.map(([header]) => header), ...books.map((book) => COLUMNS.map(([, , read]) => read(book)))];
  return `${rows.map((row) => row.map(cell).join(',')).join('\n')}\n`;
}

function toJson(books) {
  return `${JSON.stringify(books.map((book) => Object.fromEntries(COLUMNS.map(([, key, read]) => [key, read(book)]))), null, 2)}\n`;
}

/** A silent M4B of `size` bytes: what comes after the sound is a "free" box, which every player skips. */
function writeM4b(file, book, size) {
  const header = Buffer.alloc(16);
  header.writeUInt32BE(1, 0); // the length is in the eight bytes after the name
  header.write('free', 4, 'latin1');
  header.writeBigUInt64BE(BigInt(size - SILENT_M4B.length), 8);
  writeSparse(file, Buffer.concat([SILENT_M4B, header, Buffer.from(book.title)]), size);
}

/** A silent MP3 of `size` bytes: an ID3 tag with the title and room to spare, and some empty frames. */
function writeMp3(file, book, size) {
  const title = Buffer.concat([Buffer.from([3]), Buffer.from(book.title)]);
  const frame = Buffer.alloc(10);
  frame.write('TIT2', 0, 'latin1');
  frame.writeUInt32BE(title.length, 4);

  // MPEG 1 Layer III, 128 kbit/s at 44.1 kHz: 417 bytes a frame, and one of zeros is silent.
  const sound = Buffer.concat(Array.from({ length: 38 }, () => Buffer.concat([Buffer.from([0xff, 0xfb, 0x90, 0xc4]), Buffer.alloc(413)])));
  const tag = Buffer.alloc(10);
  tag.write('ID3', 0, 'latin1');
  tag[3] = 3;
  const room = Math.min(size - sound.length - tag.length, 2 ** 28 - 1);
  [21, 14, 7, 0].forEach((shift, index) => (tag[6 + index] = (room >> shift) & 0x7f));

  writeSparse(file, Buffer.concat([tag, frame, title]), tag.length + room);
  fs.appendFileSync(file, sound);
}

/** A file that starts with `start` and is zeros up to `size`, which the disk need not store. */
function writeSparse(file, start, size) {
  fs.writeFileSync(file, start);
  fs.truncateSync(file, size);
}

/** One page with the book's title on it. */
function writePdf(file, book) {
  const text = (value) => value.replace(/[\\()]/g, '\\$&');
  const content = `BT /F1 26 Tf 72 700 Td (${text(book.title)}) Tj /F1 14 Tf 0 -30 Td (Demo companion for a demo audiobook) Tj ET`;
  const objects = [
    '<</Type/Catalog/Pages 2 0 R>>',
    '<</Type/Pages/Kids[3 0 R]/Count 1>>',
    '<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>',
    `<</Length ${content.length}>>stream\n${content}\nendstream`,
    '<</Type/Font/Subtype/Type1/BaseFont/Times-Roman/Encoding/WinAnsiEncoding>>',
  ];
  let pdf = '%PDF-1.4\n';
  const offsets = objects.map((object, index) => {
    const offset = pdf.length;
    pdf += `${index + 1} 0 obj${object}endobj\n`;
    return offset;
  });
  const entries = offsets.map((offset) => `${String(offset).padStart(10, '0')} 00000 n \n`).join('');
  pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n${entries}trailer<</Size ${objects.length + 1}/Root 1 0 R>>\nstartxref\n${pdf.length}\n%%EOF\n`;
  fs.writeFileSync(file, pdf, 'latin1');
}

/** Writes the library's export in both formats, listing all the books or the given ones. */
function writeExports(folder, books = BOOKS) {
  fs.writeFileSync(path.join(folder, 'books.csv'), toCsv(books));
  fs.writeFileSync(path.join(folder, 'books.json'), toJson(books));
}

/** Puts the files of a book in the demo library's "books" folder, as a finished download does. */
function writeBook(folder, book, { fullSize = false } = {}) {
  const [audio, pdf] = filesOf(book).map((name) => path.join(folder, 'books', name));
  const size = Math.round((minutes(book) / 60) * BYTES_PER_HOUR * (fullSize ? 1 : 0.001));
  (book.format === 'mp3' ? writeMp3 : writeM4b)(audio, book, Math.max(size, 40_000));
  if (pdf) writePdf(pdf, book);
}

/** Makes the library in `folder`: the exports, the covers (with a `browser`), and the audio of `books`. */
async function makeDemo(folder, { browser = null, books = BOOKS.filter(({ missing }) => !missing), fullSize = false } = {}) {
  fs.mkdirSync(path.join(folder, 'books'), { recursive: true });
  writeExports(folder);
  if (browser) await renderCovers(browser, BOOKS, path.join(folder, 'art'));
  books.forEach((book) => writeBook(folder, book, { fullSize }));
}

async function main() {
  const { values, positionals } = parseArgs({
    allowPositionals: true,
    options: { 'full-size': { type: 'boolean' }, 'no-covers': { type: 'boolean' } },
  });
  if (positionals.length !== 1) throw new Error('Usage: node scripts/demo/make-demo.js <folder> [--full-size] [--no-covers]');

  const folder = path.resolve(positionals[0]);
  if (fs.existsSync(folder) && fs.readdirSync(folder).length > 0) throw new Error(`${folder} is not empty.`);

  const browser = values['no-covers'] ? null : await loadPlaywright().chromium.launch();
  try {
    await makeDemo(folder, { browser, fullSize: values['full-size'] });
  } finally {
    await browser?.close();
  }
  console.log(`${BOOKS.length} books, ${BOOKS.filter(({ missing }) => missing).length} of them not downloaded, in ${folder}`);
}

/** Playwright, wherever it is installed: no dependency of this repository, as only these pictures need it. */
function loadPlaywright() {
  try {
    return require('playwright');
  } catch (error) {
    if (error.code !== 'MODULE_NOT_FOUND') throw error;
    throw new Error('This needs Playwright. In the repository\u2019s folder, run "npm install --no-save playwright" and "npx playwright install chromium".');
  }
}

module.exports = { BOOKS, makeDemo, writeBook, writeExports, loadPlaywright };

if (require.main === module) {
  main().catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}

/**
 * Draws the README's illustrations as SVG, each in a light and a dark version, into docs/images:
 * banner, before-after, folder-layouts, editions and how-a-sort-decides.
 *
 * Usage: node scripts/screenshots/draw-illustrations.js [--output folder]
 *
 * Needs "npm ci" run in electron-ui, for the typefaces, and "npm install --no-save fontkit svgo" run in the
 * repository's folder.
 *
 * GitHub shows an SVG without fetching anything for it, fonts included, so all text is drawn as shapes in
 * the app's own typefaces. What it says is repeated in each file's title and description. The README's
 * column is 830 wide, which a phone shows at half the size: hence no text under 19.
 */
const fs = require('fs');
const path = require('path');
const { parseArgs } = require('util');

const repository = path.resolve(__dirname, '..', '..');
const { fontkit, svgo } = loadTools();

const WIDTH = 830;

/** The app's colors (electron-ui/src/index.css). */
const THEMES = {
  light: {
    card: '#f0f4f0', raised: '#ffffff', line: '#c5d0c8', strong: '#70807a', fg: '#14201b', muted: '#3f5047',
    accent: '#14624a', brass: '#8a5a00', branch: '#a3b2a8',
  },
  dark: {
    card: '#151e1b', raised: '#1d2824', line: '#33443d', strong: '#6a7e75', fg: '#e6ede8', muted: '#a8b8af',
    accent: '#5cc79a', brass: '#e3b45a', branch: '#566b61',
  },
};

/** The book cloths, a shade lighter in the dark so none sinks into the page. */
const CLOTH = {
  light: { bottle: '#26483a', oxblood: '#6a262a', navy: '#243456', tobacco: '#684420', plum: '#4e2e4a', teal: '#1e5058', olive: '#484c26', slate: '#383e44', brick: '#7a3826', dusk: '#3e5470' },
  dark: { bottle: '#33604d', oxblood: '#853338', navy: '#34497a', tobacco: '#80552a', plum: '#664062', teal: '#296a74', olive: '#626734', slate: '#515a62', brick: '#924630', dusk: '#506b8d' },
};
const FOIL = '#d9b25f';

const files = path.join(repository, 'electron-ui', 'node_modules', '@fontsource-variable');
const sans = fontkit.openSync(path.join(files, 'hanken-grotesk', 'files', 'hanken-grotesk-latin-wght-normal.woff2'));
const serif = fontkit.openSync(path.join(files, 'literata', 'files', 'literata-latin-wght-normal.woff2'));
const FONTS = {
  text: sans.getVariation({ wght: 440 }),
  strong: sans.getVariation({ wght: 620 }),
  title: serif.getVariation({ wght: 560 }),
};

main().catch((error) => {
  console.error(error.message);
  process.exitCode = 1;
});

async function main() {
  const { values } = parseArgs({ options: { output: { type: 'string' } } });
  const output = path.resolve(values.output ?? path.join(repository, 'docs', 'images'));
  const { MARK } = await import(path.join(repository, 'electron-ui', 'src', 'brand', 'mark.mjs'));
  fs.mkdirSync(output, { recursive: true });

  const drawings = { banner, 'before-after': beforeAfter, 'folder-layouts': folderLayouts, editions, 'how-a-sort-decides': howASortDecides };
  for (const [name, draw] of Object.entries(drawings)) {
    for (const theme of Object.keys(THEMES)) {
      const { height, title, description, body } = draw({ ...THEMES[theme], cloth: CLOTH[theme], mark: MARK });
      const svg =
        `<svg xmlns="http://www.w3.org/2000/svg" width="${WIDTH}" height="${height}" viewBox="0 0 ${WIDTH} ${height}" fill="none" role="img">` +
        `<title>${title}</title><desc>${description}</desc>${body}</svg>`;
      const { data } = svgo.optimize(svg, {
        multipass: true,
        floatPrecision: 1,
        plugins: [{ name: 'preset-default', params: { overrides: { removeDesc: false, mergePaths: false } } }],
      });
      const file = path.join(output, `${name}-${theme}.svg`);
      fs.writeFileSync(file, `${data}\n`);
      console.log(`${path.relative(process.cwd(), file)}  ${WIDTH}x${height}  ${Math.round(data.length / 1000)} KB`);
    }
  }
}

/* ---- Pieces ---- */

/** A line of text as one shape, with its left end, middle or right end (`align`) at x and its foot at y. */
function text(words, x, y, { font = 'text', size = 20, color, align = 'left' }) {
  const { glyphs, positions } = FONTS[font].layout(words);
  const scale = size / FONTS[font].unitsPerEm;
  let left = x - { left: 0, middle: 0.5, right: 1 }[align] * measure(words, { font, size });
  let shape = '';
  glyphs.forEach((glyph, index) => {
    const { xAdvance, xOffset, yOffset } = positions[index];
    shape += glyph.path.scale(scale, -scale).translate(left + xOffset * scale, y - yOffset * scale).toSVG();
    left += xAdvance * scale;
  });
  return `<path d="${shape}" fill="${color}"/>`;
}

function measure(words, { font = 'text', size = 20 }) {
  const run = FONTS[font].layout(words);
  return (run.advanceWidth * size) / FONTS[font].unitsPerEm;
}

const card = (x, y, width, height, { line, card: fill }, radius = 8) =>
  `<rect x="${x + 0.5}" y="${y + 0.5}" width="${width - 1}" height="${height - 1}" rx="${radius}" fill="${fill}" stroke="${line}"/>`;

const stroke = (d, color, width = 1.6) =>
  `<path d="${d}" stroke="${color}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round"/>`;

/** An arrow along straight lines through the points, with its head at the last. */
function arrow(points, color) {
  const [x, y] = points.at(-1);
  const [fromX, fromY] = points.at(-2);
  const [alongX, alongY] = [Math.sign(x - fromX), Math.sign(y - fromY)];
  const barb = (side) => `${x - 7 * alongX + side * 6 * alongY} ${y - 7 * alongY + side * 6 * alongX}`;
  return stroke(`M${points.map((point) => point.join(' ')).join('L')}M${barb(1)}L${x} ${y}L${barb(-1)}`, color, 1.8);
}

const folder = (x, y, color) =>
  `<path transform="translate(${x} ${y - 16}) scale(.87)" d="M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z" stroke="${color}" stroke-width="1.8" stroke-linejoin="round"/>`;

/** A closed book standing up, as small as a letter. */
const smallBook = (x, y, color) =>
  `<rect x="${x + 4}" y="${y - 15}" width="12" height="17" rx="1.5" fill="${color}"/><path d="M${x + 4} ${y - 11.5}h12" stroke="${FOIL}" stroke-width="1.2"/>`;

function spine(x, foot, width, height, color) {
  return `<rect x="${x}" y="${foot - height}" width="${width}" height="${height}" rx="2" fill="${color}"/>` +
    `<path d="M${x} ${foot - height + 11.5}h${width}M${x} ${foot - 9.5}h${width}" stroke="${FOIL}"/>`;
}

function logo(x, y, size, { arch, books, shelf, size: grid }, { accent, brass }) {
  const rect = ({ x: left, y: top, width, height, rx }, color) =>
    `<rect x="${left}" y="${top}" width="${width}" height="${height}" rx="${rx}" fill="${color}"/>`;
  return `<g transform="translate(${x} ${y}) scale(${size / grid})"><path d="${arch.d}" stroke="${accent}" stroke-width="${arch.width}"/>` +
    `${books.map((book, index) => rect(book, index === 1 ? brass : accent)).join('')}${shelf ? rect(shelf, accent) : ''}</g>`;
}

/**
 * Folders inside one another: each row is [depth, name, look], where look is 'folder', 'number' (a folder
 * named after the book's number) or the color of the book a file is.
 */
function tree(rows, x, top, theme, { rowHeight = 32, size = 20 } = {}) {
  const step = 25;
  return rows.map(([depth, name, look], index) => {
    const foot = top + index * rowHeight + 20;
    const left = x + depth * step;
    // Down from the folder it is in, or from the one before it there, and across to this one.
    const above = rows.slice(0, index).findLastIndex(([other]) => other <= depth);
    const from = rows[above]?.[0] === depth ? top + above * rowHeight + 13 : foot - rowHeight + 6;
    const branch = depth === 0 ? '' : stroke(`M${left - step + 9.5} ${from}V${foot - 7}H${left - 3}`, theme.branch, 1.5);
    const isFolder = look === 'folder' || look === 'number';
    const icon = isFolder ? folder(left, foot, theme.accent) : smallBook(left - 2, foot, look);
    const color = look === 'number' ? theme.brass : look === 'folder' ? theme.fg : theme.muted;
    return branch + icon + text(name, left + 27, foot, { size, color, font: look === 'number' ? 'strong' : 'text' });
  }).join('');
}

/* ---- Drawings ---- */

/** The logo and the name on a shelf, between books. */
function banner(theme) {
  const { cloth, fg, accent, mark } = theme;
  const foot = 142;
  const left = [
    [18, 116, 'oxblood'], [18, 116, 'oxblood'], [24, 96, 'tobacco'], [27, 138, 'bottle'], [20, 122, 'slate'],
  ];
  const right = [
    [22, 128, 'teal'], [26, 108, 'plum'], [18, 138, 'olive'], [24, 118, 'navy'], [17, 100, 'brick'],
  ];
  const gap = 3;
  const row = (books, start) => {
    let x = start;
    return books.map(([width, height, color]) => {
      const book = spine(x, foot, width, height, cloth[color]);
      x += width + gap;
      return book;
    }).join('');
  };
  const rowWidth = (books) => books.reduce((sum, [width]) => sum + width + gap, -gap);
  const inset = 16;

  const nameSize = 45;
  const name = { font: 'title', size: nameSize };
  const lines = ['OpenAudible', 'Book Organizer'];
  const markSize = 116;
  const nameWidth = Math.max(...lines.map((line) => measure(line, name)));
  const start = (WIDTH - markSize - 18 - nameWidth) / 2;
  // The mark stands on this shelf in place of its own.
  const markFoot = (mark.books[0].y + mark.books[0].height) / mark.size;
  return {
    height: 148,
    title: 'OpenAudible Book Organizer',
    description: 'The logo, headphones whose ear cups are books, and the name on a shelf between cloth-bound books.',
    body:
      row(left, inset) + row(right, WIDTH - inset - rowWidth(right)) +
      logo(start, foot - markFoot * markSize, markSize, { ...mark, shelf: null }, theme) +
      text(lines[0], start + markSize + 18, foot - 69, { ...name, color: fg }) +
      text(lines[1], start + markSize + 18, foot - 16, { ...name, color: fg }) +
      `<rect y="${foot}" width="${WIDTH}" height="6" rx="2" fill="${accent}"/>`,
  };
}

function beforeAfter(theme) {
  const { cloth, fg, muted } = theme;
  const books = [
    ['Anne of Avonlea', cloth.oxblood], ['A Study in Scarlet', cloth.olive], ['Dracula', cloth.plum],
    ['The Sign of the Four', cloth.olive], ['Anne of Green Gables', cloth.oxblood],
  ];
  const file = (title) => [`${title}.m4b`, books.find(([other]) => other === title)[1]];
  const rows = [
    [0, 'Arthur Conan Doyle', 'folder'],
    [1, 'Sherlock Holmes', 'folder'],
    [2, 'Book 1', 'number'], [3, ...file('A Study in Scarlet')],
    [2, 'Book 2', 'number'], [3, ...file('The Sign of the Four')],
    [0, 'Bram Stoker', 'folder'],
    [1, 'Dracula', 'folder'], [2, ...file('Dracula')],
    [0, 'L. M. Montgomery', 'folder'],
    [1, 'Anne of Green Gables', 'folder'],
    [2, 'Book 1', 'number'], [3, ...file('Anne of Green Gables')],
    [2, 'Book 2', 'number'], [3, ...file('Anne of Avonlea')],
  ];
  const height = 74 + rows.length * 32 + 14;
  const leftWidth = 338;
  const right = 412;
  const leftHeight = 74 + books.length * 40 + 8;
  const leftTop = (height - leftHeight) / 2;
  const heading = { font: 'title', size: 24, color: fg };
  return {
    height,
    title: 'Before and after a sort',
    description:
      'Before: one folder with the files Anne of Avonlea, A Study in Scarlet, Dracula, The Sign of the Four and Anne of Green Gables. ' +
      'After: a folder per author, in it a folder per series and per book, such as Arthur Conan Doyle, Sherlock Holmes, Book 1.',
    body:
      card(0, leftTop, leftWidth, leftHeight, theme) + text('Before', 24, leftTop + 42, heading) +
      books.map(([title, color], index) => {
        const foot = leftTop + 86 + index * 40;
        return smallBook(20, foot, color) + text(`${title}.m4b`, 48, foot, { color: muted });
      }).join('') +
      arrow([[leftWidth + 14, height / 2], [right - 14, height / 2]], theme.strong) +
      card(right, 0, WIDTH - right, height, theme) + text('After', right + 24, 42, heading) +
      tree(rows, right + 24, 66, theme),
  };
}

function folderLayouts(theme) {
  const file = ['A Study in Scarlet.m4b', theme.cloth.olive];
  const author = [0, 'Arthur Conan Doyle', 'folder'];
  const series = [1, 'Sherlock Holmes', 'folder'];
  const layouts = [
    ['Book number', [author, series, [2, 'Book 1', 'number'], [3, ...file]]],
    ['Number and title', [author, series, [2, 'Book 1 - A Study in Scarlet', 'number'], [3, ...file]]],
    ['Series and title', [author, series, [2, 'A Study in Scarlet', 'folder'], [3, ...file]]],
    ['Author and title', [author, [1, 'A Study in Scarlet', 'folder'], [2, ...file]]],
  ];
  const [width, height, gap] = [406, 212, 18];
  return {
    height: 2 * height + gap + 48,
    title: 'The four folder layouts',
    description:
      'Book number: Author, Series, Book 1. Number and title: Author, Series, Book 1 - A Study in Scarlet. ' +
      'Series and title: Author, Series, A Study in Scarlet. Author and title: Author, A Study in Scarlet. ' +
      'A book outside a series always goes in Author, Title.',
    body:
      layouts.map(([name, rows], index) => {
        const x = (index % 2) * (width + gap);
        const y = Math.floor(index / 2) * (height + gap);
        return card(x, y, width, height, theme) + text(name, x + 24, y + 41, { font: 'title', size: 24, color: theme.fg }) +
          tree(rows, x + 24, y + 62, theme, { rowHeight: 34 });
      }).join('') +
      text('A book outside a series always goes in Author/Title.', WIDTH / 2, 2 * height + gap + 36, { color: theme.muted, align: 'middle' }),
  };
}

function editions(theme) {
  const { cloth, raised, strong, accent, line, fg, muted, mark } = theme;
  const [width, height, gap] = [262, 286, 22];
  const middle = width / 2;

  const app = (x, y) => {
    const [left, top, w, h] = [x + middle - 88, y + 26, 176, 116];
    const covers = ['oxblood', 'teal', 'tobacco', 'navy', 'bottle', 'plum'].map((color, index) =>
      `<rect x="${left + 58 + (index % 3) * 37}" y="${top + 32 + Math.floor(index / 3) * 38}" width="30" height="30" rx="2" fill="${cloth[color]}"/>`).join('');
    return `<rect x="${left}" y="${top}" width="${w}" height="${h}" rx="7" fill="${raised}" stroke="${strong}" stroke-width="1.8"/>` +
      stroke(`M${left + 1} ${top + 20}H${left + w - 1}M${left + 46} ${top + 21}V${top + h - 1}`, line, 1.6) +
      stroke(`M${left + 12} ${top + 38}h22M${left + 12} ${top + 52}h22M${left + 12} ${top + 66}h22`, strong, 2.4) + covers;
  };

  const server = (x, y) => {
    const [left, top] = [x + middle - 88, y + 74];
    const unit = (offset) =>
      `<rect x="${left}" y="${top + offset}" width="176" height="31" rx="5" fill="${raised}" stroke="${strong}" stroke-width="1.8"/>` +
      `<circle cx="${left + 18}" cy="${top + offset + 15.5}" r="3.6" fill="${accent}"/>` +
      stroke(`M${[0, 1, 2, 3, 4].map((slot) => `${left + 106 + slot * 13} ${top + offset + 10}v11`).join('M')}`, strong, 1.8);
    return logo(x + middle - 34, top - 57, 70, { ...mark, shelf: null }, theme) + unit(0) + unit(37);
  };

  const container = (x, y) => {
    const [left, top, w, h] = [x + middle - 88, y + 38, 176, 104];
    const ribs = [16, 28, 40, 136, 148, 160].map((rib) => `M${left + rib} ${top + 16}V${top + h - 16}`).join('');
    return `<rect x="${left}" y="${top}" width="${w}" height="${h}" rx="4" fill="${raised}" stroke="${strong}" stroke-width="1.8"/>` +
      stroke(`M${left + 1} ${top + 8}H${left + w - 1}M${left + 1} ${top + h - 8}H${left + w - 1}`, strong, 1.4) + stroke(ribs, line, 2.4) +
      logo(x + middle - 36, top + 14, 72, mark, theme);
  };

  const columns = [
    ['Desktop', app, ['An app with a window', 'and a tray icon']],
    ['Server', server, ['A web page and', 'a command line']],
    ['Docker', container, ['The same web page,', 'in a container']],
  ];
  return {
    height,
    title: 'The three editions',
    description:
      'Desktop: an app with a window and a tray icon. Server: a web page and a command line. Docker: the same web page, in a container.',
    body: columns.map(([name, draw, lines], index) => {
      const x = index * (width + gap);
      return card(x, 0, width, height, theme) + draw(x, 0) +
        text(name, x + middle, 192, { font: 'title', size: 26, color: fg, align: 'middle' }) +
        lines.map((words, row) => text(words, x + middle, 228 + row * 28, { color: muted, align: 'middle' })).join('');
    }).join(''),
  };
}

function howASortDecides(theme) {
  const { fg, muted, strong, accent, raised, line, cloth } = theme;
  const top = 48;
  const [rowHeight, gap] = [72, 20];
  const at = (row) => top + row * (rowHeight + gap);
  const [questions, questionWidth, outcomes] = [240, 290, 604];
  const outcomeWidth = WIDTH - outcomes;
  const steps = [
    [['Is its file in the', 'source folder?'], 'no', 'Not found', 'nothing to copy yet'],
    [['Is there a copy in', 'the destination?'], 'no', 'New', 'copied'],
    [['Has the file changed', 'since it was copied?'], 'yes', 'Updated', 'copied again'],
    [['Does it belong in', 'another folder now?'], 'yes', 'Moved', 'not copied again'],
    [null, 'no', 'Up to date', 'left as it is'],
  ];
  const height = at(steps.length - 1) + rowHeight + 1;
  const heading = { font: 'title', size: 22, color: fg };

  const body = steps.map(([question, answer, outcome, effect], row) => {
    const y = at(row);
    const middle = y + rowHeight / 2;
    const center = questions + questionWidth / 2;
    const result =
      `<rect x="${outcomes + 0.5}" y="${y + 0.5}" width="${outcomeWidth - 1}" height="${rowHeight - 1}" rx="8" fill="${theme.card}" stroke="${line}"/>` +
      text(outcome, outcomes + 20, y + 31, { font: 'strong', size: 21, color: accent }) + text(effect, outcomes + 20, y + 56, { size: 19, color: muted });
    if (!question) {
      return stroke(`M${center} ${at(row - 1) + rowHeight + 2}V${middle}`, strong, 1.8) + arrow([[center, middle], [outcomes - 8, middle]], strong) +
        text(answer, (questions + questionWidth + outcomes - 8) / 2, middle - 9, { size: 19, color: muted, align: 'middle' }) + result;
    }
    const next = row < steps.length - 2 ? arrow([[center, y + rowHeight + 2], [center, at(row + 1) - 3]], strong) : '';
    return `<rect x="${questions + 0.5}" y="${y + 0.5}" width="${questionWidth - 1}" height="${rowHeight - 1}" rx="8" fill="${raised}" stroke="${strong}"/>` +
      question.map((words, index) => text(words, center, y + 31 + index * 25, { color: fg, align: 'middle' })).join('') +
      arrow([[questions + questionWidth + 3, middle], [outcomes - 8, middle]], strong) +
      text(answer, (questions + questionWidth + outcomes - 8) / 2, middle - 9, { size: 19, color: muted, align: 'middle' }) + next + result;
  }).join('');

  const sourceWidth = 194;
  const sourceHeight = height - top - 1;
  const rows = ['oxblood', 'olive', 'plum', 'teal'];
  const eye = (x, y) => `<g transform="translate(${x} ${y}) scale(1.35)" stroke="${accent}" stroke-width="1.6" stroke-linejoin="round"><path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z"/><circle cx="12" cy="12" r="3"/></g>`;
  const source =
    `<rect x="1" y="${top + 1}" width="${sourceWidth - 2}" height="${sourceHeight - 1}" rx="8" fill="${theme.card}" stroke="${accent}" stroke-width="1.8" stroke-dasharray="6 5"/>` +
    folder(20, top + 37, accent) + text('source folder', 48, top + 37, { color: fg }) +
    rows.map((color, index) => smallBook(44, top + 76 + index * 32, cloth[color]) +
      stroke(`M72 ${top + 69 + index * 32}h${[78, 60, 86, 52][index]}`, line, 5)).join('') +
    stroke(`M20 ${top + 208}H${sourceWidth - 20}`, line, 1.4) +
    `<path transform="translate(20 ${top + 226}) scale(.87)" d="M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7ZM14 2v4a2 2 0 0 0 2 2h4M8 13h2M14 13h2M8 17h2M14 17h2" stroke="${accent}" stroke-width="1.8" stroke-linejoin="round" stroke-linecap="round"/>` +
    text('books export', 48, top + 243, { color: fg }) +
    eye(sourceWidth / 2 - 16, top + 296) +
    text('Only read,', sourceWidth / 2, top + 356, { font: 'strong', size: 21, color: accent, align: 'middle' }) +
    text('never changed', sourceWidth / 2, top + 382, { font: 'strong', size: 21, color: accent, align: 'middle' });

  return {
    height,
    title: 'How a sort decides what to do with each book',
    description:
      'For each book in the export. No file in the source folder: not found. No copy in the destination: new, and copied. ' +
      'The file changed since it was copied: updated, copied again. It belongs in another folder now: moved, not copied again. ' +
      'Otherwise it is up to date and left as it is. The source folder and the export are only read, never changed.',
    body:
      text('OpenAudible', sourceWidth / 2, 26, { ...heading, align: 'middle' }) +
      text('For each book', questions + questionWidth / 2, 26, { ...heading, align: 'middle' }) +
      text('Your library', outcomes + outcomeWidth / 2, 26, { ...heading, align: 'middle' }) +
      source + arrow([[sourceWidth + 3, at(0) + rowHeight / 2], [questions - 6, at(0) + rowHeight / 2]], strong) + body,
  };
}

function loadTools() {
  try {
    return { fontkit: require('fontkit'), svgo: require('svgo') };
  } catch (error) {
    if (error.code !== 'MODULE_NOT_FOUND') throw error;
    console.error('This needs fontkit and svgo. In the repository\u2019s folder, run "npm install --no-save fontkit svgo".');
    return process.exit(1);
  }
}

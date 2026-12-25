/**
 * Takes the pictures of the app that the README and docs show, in light and dark, from the real thing: it
 * builds the web page and the backend, starts them on a demo library (see scripts/demo), has them sort
 * it a few times, and photographs each page. Everything it makes and starts is gone again afterwards,
 * except the pictures.
 *
 * Usage: node scripts/screenshots/take-screenshots.js [--version X.Y.Z] [--output folder] [--only name,name]
 *   --version   what the app says its version is; electron-ui/package.json's by default
 *   --output    docs/images by default
 *   --only      just these pictures: library, series, details, sort, preview, finished, automation, history, phone
 *
 * Needs the .NET SDK, "npm ci" run in electron-ui, Playwright with its Chromium, and some 3 GB free for
 * the copies the demo sorts make.
 *
 * The pictures come out the same whenever and wherever they are taken: the browser's clock stands still
 * at NOW, the backend's answers are moved to that moment, and the temporary folder is shown as ROOT.
 */
const { execFileSync, spawn } = require('child_process');
const fs = require('fs');
const net = require('net');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');
const { BOOKS, loadPlaywright, makeDemo, writeBook, writeExports } = require('../demo/make-demo');

const repository = path.resolve(__dirname, '..', '..');
const frontend = path.join(repository, 'electron-ui');
const sharp = require(path.join(frontend, 'node_modules', 'sharp'));

const NOW = Date.parse('2026-12-04T19:42:00Z');
const ROOT = '/audiobooks';
const WINDOW = { width: 1320, height: 860 };
const PHONE = { width: 390, height: 844 };
const SCALE = 2;
const THEMES = ['light', 'dark'];

const MINUTE = 60_000;
const DAY = 24 * 60 * MINUTE;

/** The latest books, which the last sort of the demo files, and one that has been downloaded again since. */
const NEW_BOOKS = 9;
const DOWNLOADED_AGAIN = 'Pride and Prejudice';

const { values: options } = parseArgs({
  options: { version: { type: 'string' }, output: { type: 'string' }, only: { type: 'string' } },
});
const version = options.version ?? require(path.join(frontend, 'package.json')).version;
const output = path.resolve(options.output ?? path.join(repository, 'docs', 'images'));
const wanted = options.only?.split(',');

const work = fs.mkdtempSync(path.join(os.tmpdir(), 'book-organizer-pictures-'));
const library = path.join(work, 'library');
const source = path.join(library, 'OpenAudible');
const data = path.join(work, 'data');
let server = null;
let browser = null;

main()
  .catch((error) => {
    console.error(error);
    if (server) console.error(server.log.join(''));
    process.exitCode = 1;
  })
  .finally(async () => {
    await browser?.close();
    await stopServer();
    fs.rmSync(work, { recursive: true, force: true, maxRetries: 10 });
  });

// Stopped half-way, it leaves nothing running or lying about either.
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) {
  process.once(signal, () => {
    server?.child.kill('SIGKILL');
    fs.rmSync(work, { recursive: true, force: true, maxRetries: 10 });
    process.exit(1);
  });
}

async function main() {
  build();
  browser = await loadPlaywright().chromium.launch();
  fs.mkdirSync(path.join(library, 'Library'), { recursive: true });
  fs.mkdirSync(output, { recursive: true });

  const books = [...BOOKS].sort((a, b) => a.purchased.localeCompare(b.purchased));
  await liveWithIt(books.slice(0, -NEW_BOOKS));

  // What the pictures are about: a library already sorted, and some books that arrived since.
  await startServer();
  writeExports(source);
  const arrived = [...books.slice(-NEW_BOOKS), books.find(({ title }) => title === DOWNLOADED_AGAIN)];
  arrived.forEach((book) => writeBook(source, book, { fullSize: true }));

  await picture('library', '#library', byDateBought);
  await picture('series', '#library', (page) => page.getByRole('radio', { name: 'Series' }).click());
  await picture('details', '#library', async (page) => {
    await byDateBought(page);
    await page.getByRole('button', { name: /^The Hound of the Baskervilles/ }).click();
  });
  await picture('sort', '#sort');

  await api('POST', 'sort/preview');
  await finished('sort/preview');
  await picture('preview', '#sort');
  await phonePicture();

  await sort();
  await picture('finished', '#sort');
  await picture('history', '#history');

  // Set only now, or the books that arrived would be sorted without being asked for.
  await api('PUT', 'settings', { schedule: { mode: 'changes' } });
  while (!(await api('GET', 'schedule')).watch?.lastCheckedUtc) await wait(200);
  await picture('automation', '#automation');
}

/* ---- The app ---- */

function build() {
  const run = (command, args, cwd) =>
    execFileSync(command, args, {
      cwd, stdio: ['ignore', 'inherit', 'inherit'], env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: '1' },
    });
  console.log('Building the backend and the web page');
  run('dotnet', [
    'publish', path.join(repository, 'ManagerApi', 'ManagerApi.csproj'), '-c', 'Release', '-v', 'quiet', '--nologo',
    '--artifacts-path', path.join(work, 'build'), '-o', path.join(work, 'app'), `-p:Version=${version}`,
  ], repository);
  run(process.execPath, [
    path.join(frontend, 'node_modules', 'vite', 'bin', 'vite.js'), 'build', '--logLevel', 'warn',
    '--outDir', path.join(work, 'app', 'wwwroot'), '--emptyOutDir',
  ], frontend);
}

async function startServer() {
  const port = await freePort();
  // What this computer may have set for an organizer of its own would show on the page.
  const ours = /^(CSV_PATH|SOURCE_PATH|DESTINATION_PATH|FOLDER_LAYOUT|COMPARISON_MODE|COPY_COVERS|WRITE_DETAILS|(SORT|OABO|WEBHOOK|ASPNETCORE)_\w+)$/;
  const environment = Object.fromEntries(Object.entries(process.env).filter(([name]) => !ours.test(name)));
  const child = spawn('dotnet', [path.join(work, 'app', 'ManagerApi.dll')], {
    env: {
      ...environment,
      ASPNETCORE_URLS: `http://127.0.0.1:${port}`,
      OABO_SETTINGS_PATH: path.join(data, 'settings.json'),
      OABO_EDITION: 'server',
      CHECK_FOR_UPDATES: 'false',
      TZ: 'Etc/UTC',
    },
  });
  server = { child, port, log: [], startedAt: Date.now() };
  for (const stream of [child.stdout, child.stderr]) stream.on('data', (chunk) => server?.log.push(String(chunk)));

  for (let attempt = 0; attempt < 100; attempt++) {
    if (child.exitCode !== null) throw new Error('The backend stopped.');
    if (await api('GET', 'health').catch(() => null)) return;
    await wait(200);
  }
  throw new Error('The backend does not answer.');
}

async function stopServer() {
  if (!server) return;
  const { child } = server;
  if (child.exitCode === null && child.signalCode === null) {
    const gone = new Promise((resolve) => child.once('exit', resolve));
    child.kill('SIGTERM');
    const timer = setTimeout(() => child.kill('SIGKILL'), 10_000);
    await gone;
    clearTimeout(timer);
  }
  server = null;
}

async function api(method, route, body) {
  const response = await fetch(`http://127.0.0.1:${server.port}/api/${route}`, {
    method,
    headers: { 'content-type': 'application/json' },
    body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
  });
  const text = await response.text();
  if (!response.ok) throw new Error(`${method} ${route}: ${response.status} ${text}`);
  return text ? JSON.parse(text) : null;
}

/** Waits for a sort (or a preview) to end, and answers with how it went. */
async function finished(route) {
  for (;;) {
    const status = await api('GET', route);
    if (status.state === 'finished') {
      if (status.error) throw new Error(`${route}: ${status.error}`);
      return status;
    }
    await wait(150);
  }
}

async function sort() {
  await api('POST', 'sort/start', { createDestination: true });
  return finished('sort/progress');
}

/**
 * The weeks before: the books come in a few at a time, and each time are sorted. The sorts are real; only
 * their dates are put back afterwards, and all but the first are said to have started by themselves.
 */
async function liveWithIt(books) {
  const visits = [
    { upTo: 20, daysAgo: 23, at: '20:12', minutes: 16, trigger: 'manual' },
    { upTo: 26, daysAgo: 16, at: '07:31', minutes: 5, trigger: 'scheduled' },
    { upTo: 33, daysAgo: 8, at: '18:04', minutes: 7, trigger: 'scheduled' },
    { upTo: books.length, daysAgo: 1, at: '21:26', minutes: 3, trigger: 'scheduled' },
  ];

  await makeDemo(source, { browser, books: [] });
  await startServer();
  await api('PUT', 'settings', {
    csvPath: path.join(source, 'books.csv'),
    sourcePath: path.join(source, 'books'),
    destinationPath: path.join(library, 'Library'),
    copyCovers: true,
    writeDetails: true,
  });
  let known = 0;
  for (const { upTo } of visits) {
    writeExports(source, books.slice(0, upTo));
    books.slice(known, upTo).filter(({ missing }) => !missing).forEach((book) => writeBook(source, book));
    known = upTo;
    await sort();
  }
  await stopServer();

  // The dates are chosen as seen from NOW and stored as seen from today. The newest is first in the file.
  const today = Date.now();
  const historyFile = path.join(data, 'history.json');
  const history = JSON.parse(fs.readFileSync(historyFile, 'utf8'));
  history.runs.forEach((run, index) => {
    const { daysAgo, at, minutes, trigger } = visits.at(-1 - index);
    const day = isoTime(NOW - daysAgo * DAY).slice(0, 10);
    const started = Date.parse(`${day}T${at}:00Z`) - NOW + today;
    Object.assign(run, { trigger, startedUtc: isoTime(started), finishedUtc: isoTime(started + minutes * MINUTE) });
  });
  fs.writeFileSync(historyFile, JSON.stringify(history));

  const settingsFile = path.join(data, 'settings.json');
  const settings = JSON.parse(fs.readFileSync(settingsFile, 'utf8'));
  const { startedUtc, finishedUtc, trigger, counts, problemCount } = history.runs[0];
  settings.schedule = {
    ...settings.schedule,
    lastSuccessUtc: startedUtc,
    lastRun: { startedUtc, finishedUtc, trigger, counts, problemCount, isCanceled: false, error: null, errorCode: null },
  };
  fs.writeFileSync(settingsFile, JSON.stringify(settings));
}

/* ---- The pictures ---- */

/** The latest books first, so the page starts with some of everything. */
async function byDateBought(page) {
  await page.getByLabel('Sort by').selectOption('purchaseDate');
}

/**
 * An answer of the backend as it would be at NOW in ROOT. What happened before this server started keeps
 * its distance to now, and what happened since has only just happened, however long the pictures take.
 */
function asSeenNow(text) {
  const { startedAt } = server;
  return text
    .replaceAll(library, ROOT)
    .replace(/"\d{4}-\d\d-\d\dT[\d:.]+Z"/g, (quoted) => {
      const time = Date.parse(quoted.slice(1, -1));
      return JSON.stringify(isoTime(time < startedAt ? NOW - startedAt + time : NOW + (time - startedAt) / 1000));
    });
}

/** Opens a page of the app, has `act` do with it what the picture needs, and photographs it. */
async function photograph(theme, viewport, address, act = async () => {}) {
  const isPhone = viewport === PHONE;
  const context = await browser.newContext({
    viewport, deviceScaleFactor: SCALE, colorScheme: theme, locale: 'en-US', timezoneId: 'UTC',
    reducedMotion: 'reduce', isMobile: isPhone, hasTouch: isPhone,
  });
  const page = await context.newPage();
  const problems = [];
  let isDone = false;
  page.on('pageerror', (error) => problems.push(error.message));
  await page.clock.setFixedTime(NOW + 1000);
  // Covers go straight through. An answer the page no longer waits for, once it is closed, is no loss.
  await page.route(({ pathname }) => pathname.startsWith('/api/') && pathname !== '/api/books/cover', async (route) => {
    try {
      const response = await route.fetch();
      await route.fulfill({ response, body: asSeenNow(await response.text()) });
    } catch (error) {
      if (!isDone) problems.push(`${route.request().url()}: ${error.message}`);
    }
  });

  await page.goto(`http://127.0.0.1:${server.port}/${address}`);
  await settled(page);
  await act(page);
  await settled(page);
  const image = await page.screenshot();
  isDone = true;
  await context.close();
  if (problems.length > 0) throw new Error(`The page went wrong: ${problems.join('; ')}`);
  return image;
}

/** Until nothing is being asked for any more, and every cover on screen is there and has faded in. */
async function settled(page) {
  await page.waitForLoadState('networkidle').catch(() => {});
  await page.evaluate(() => document.fonts.ready);
  await page.waitForFunction(() => [...document.images].every((image) => image.complete));
  await wait(500);
}

async function picture(name, address, act) {
  if (wanted && !wanted.includes(name)) return;
  for (const theme of THEMES) {
    const image = await photograph(theme, WINDOW, address, act);
    await save(`${name}-${theme}.png`, await framed(image, WINDOW, theme, 10));
  }
}

/** Three pages side by side, as a phone shows them. */
async function phonePicture() {
  if (wanted && !wanted.includes('phone')) return;
  const gap = 36;
  for (const theme of THEMES) {
    const screens = [
      await photograph(theme, PHONE, '#library', byDateBought),
      await photograph(theme, PHONE, '#library', (page) => page.getByRole('radio', { name: 'Series' }).click()),
      await photograph(theme, PHONE, '#sort'),
    ];
    const width = screens.length * PHONE.width + (screens.length - 1) * gap;
    const layers = await Promise.all(screens.map(async (screen, index) => ({
      input: await framed(screen, PHONE, theme, 28),
      left: index * (PHONE.width + gap) * SCALE,
      top: 0,
    })));
    const canvas = sharp({ create: { width: width * SCALE, height: PHONE.height * SCALE, channels: 4, background: '#0000' } });
    await save(`phone-${theme}.png`, await canvas.composite(layers).png().toBuffer());
  }
}

/** Rounded corners and a hairline, so the picture has an edge on a page of its own color. */
async function framed(image, { width, height }, theme, radius) {
  const rect = (more) => Buffer.from(
    `<svg xmlns="http://www.w3.org/2000/svg" width="${width * SCALE}" height="${height * SCALE}" viewBox="0 0 ${width} ${height}">${more}</svg>`
  );
  const line = theme === 'dark' ? '#33443d' : '#c3cfc6';
  return sharp(image)
    .composite([
      { input: rect(`<rect width="${width}" height="${height}" rx="${radius}"/>`), blend: 'dest-in' },
      { input: rect(`<rect x=".5" y=".5" width="${width - 1}" height="${height - 1}" rx="${radius - 0.5}" fill="none" stroke="${line}"/>`) },
    ])
    .png()
    .toBuffer();
}

/**
 * Kept to the pixel where that is small enough, and in 256 colors where many covers make it large.
 * Without dithering, which leaves blotches in areas as flat as the covers'.
 */
async function save(name, image) {
  let data = await sharp(image).png({ compressionLevel: 9 }).toBuffer();
  if (data.length > 400_000) data = await sharp(image).png({ palette: true, quality: 100, dither: 0, effort: 10 }).toBuffer();
  const file = path.join(output, name);
  fs.writeFileSync(file, data);
  console.log(`${path.relative(process.cwd(), file)}  ${Math.round(data.length / 1000)} KB`);
}

/* ---- Small things ---- */

const wait = (milliseconds) => new Promise((resolve) => setTimeout(resolve, milliseconds));
const isoTime = (time) => new Date(time).toISOString();

function freePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer().once('error', reject);
    probe.listen(0, '127.0.0.1', () => {
      const { port } = probe.address();
      probe.close(() => resolve(port));
    });
  });
}

/**
 * Starts the installed desktop app the way a user would and checks that it works: the window opens on
 * the page, the page reaches the backend, a click sorts a small library, closing the window ends
 * everything, and the next start, whose log nobody can read, remembers the settings.
 *
 * Usage: node scripts/smoke-test-desktop.js <program> [--screenshots <folder>] [-- <options for the app>]
 * Meant for a computer nobody uses: it changes the app's own settings. On Linux without a screen, run it
 * with "xvfb-run --auto-servernum". Needs Node.js 22 or newer.
 */
const assert = require('assert/strict');
const { spawn } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

const PORT = 9333;
const WAIT_MS = 90_000;

const args = process.argv.slice(2);
const appOptions = args.includes('--') ? args.splice(args.indexOf('--')).slice(1) : [];
const screenshots = args.includes('--screenshots') ? args.splice(args.indexOf('--screenshots'), 2)[1] : null;
const [program] = args;
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'book-organizer desktop test '));

main()
  .catch((error) => {
    console.error(error);
    process.exitCode = 1;
  })
  .finally(() => fs.rmSync(work, { recursive: true, force: true, maxRetries: 10 }))
  // A window that never closed would otherwise keep the build waiting for hours.
  .finally(() => process.exit());

async function main() {
  const library = makeLibrary();

  const first = await start();
  await first.until('the page to be drawn', `document.querySelector('nav') !== null`);
  assert.ok(await first.run('window.electronAPI.backendUrl'), 'The backend was not started');
  await first.until('the backend to answer', `fetch(window.electronAPI.backendUrl + '/api/health').then((r) => r.ok, () => false)`);

  const saved = await first.run(`fetch(window.electronAPI.backendUrl + '/api/settings', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: ${JSON.stringify(JSON.stringify({ ...library.settings, keepRunningInBackground: false, checkForUpdates: false }))},
  }).then(async (r) => ({ ok: r.ok, body: await r.text() }))`);
  assert.ok(saved.ok, saved.body);

  await first.run('location.reload()').catch(() => {});
  await first.until('the book to be listed', `document.body.innerText.includes('Étude')`);
  await first.picture('library');
  await first.run(`location.hash = 'sort'`);
  await first.click('Start sorting');
  await until('the book to be sorted', () => fs.existsSync(library.sorted));
  assert.equal(fs.readFileSync(library.sorted, 'utf8'), 'audio');
  await first.until('the page to say so', `document.body.innerText.includes('Finished')`);
  await first.picture('sort');

  // A second start only brings the first one's window up.
  const second = spawn(program, appOptions, { stdio: 'ignore' });
  assert.equal(await exitOf(second), 0, 'A second copy of the app did not make way for the first');

  await closes(first);

  const again = await start({ withoutOutput: true });
  await again.until('the book to be listed again', `document.body.innerText.includes('Étude')`);
  await closes(again);
  console.log('The desktop app works.');
}

function makeLibrary() {
  const [source, destination, csv] = ['source', 'library', 'books.csv'].map((name) => path.join(work, name));
  fs.mkdirSync(source);
  fs.mkdirSync(destination);
  fs.writeFileSync(path.join(source, 'B001.m4b'), 'audio');
  fs.writeFileSync(csv, 'Title,Author,Series Name,Series Sequence,File name\nÉtude,Ann Author,Studies,1,B001\n');
  return {
    settings: { csvPath: csv, sourcePath: source, destinationPath: destination },
    sorted: path.join(destination, 'Ann Author', 'Studies', 'Book 1', 'Étude.m4b'),
  };
}

/** Closes the window as its own button does, and waits for the app and its backend to be gone. */
async function closes(app) {
  const backend = await app.run('window.electronAPI.backendUrl');
  await app.run('void window.electronAPI.close()').catch(() => {});
  assert.equal(await exitOf(app.child), 0, 'The app did not end well');
  await until('the backend to be gone', () => fetch(`${backend}/api/health`).then(() => false, () => true));
}

/** Runs in the page, with its document as "this". */
function clickButton(label) {
  const button = [...this.querySelectorAll('button')].find((b) => b.innerText.trim() === label && !b.disabled);
  button?.click();
  return button !== undefined;
}

/** The app with its window open, spoken to over Chromium's own debugging protocol. */
async function start({ withoutOutput = false } = {}) {
  const child = spawn(program, [`--remote-debugging-port=${PORT}`, ...appOptions], {
    stdio: withoutOutput ? ['inherit', 'pipe', 'pipe'] : 'inherit',
  });
  // As when the app goes on after the terminal it was started from: whatever it logs fails to be written.
  child.stdout?.destroy();
  child.stderr?.destroy();
  const page = await until('the window to open', async () => {
    assert.equal(child.exitCode ?? child.signalCode, null, 'The app stopped while starting');
    const targets = await fetch(`http://127.0.0.1:${PORT}/json/list`).then((r) => r.json(), () => []);
    return targets.find((target) => target.type === 'page');
  });

  const socket = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.onopen = resolve;
    socket.onerror = reject;
  });
  const waiting = new Map();
  let calls = 0;
  socket.onmessage = ({ data }) => {
    const answer = JSON.parse(data);
    const settle = waiting.get(answer.id);
    waiting.delete(answer.id);
    if (typeof settle === 'function') settle(answer);
  };
  socket.onclose = () => waiting.forEach((settle) => settle({ error: { message: 'The window is gone' } }));
  const send = (method, params) =>
    new Promise((resolve, reject) => {
      waiting.set(++calls, ({ error, result }) => (error ? reject(new Error(error.message)) : resolve(result)));
      socket.send(JSON.stringify({ id: calls, method, params }));
      // An error window of Electron's own stops the app until somebody closes it.
      setTimeout(() => reject(new Error('The app does not answer')), WAIT_MS);
    });

  const resultOf = ({ result, exceptionDetails }) => {
    if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
    return result;
  };
  const run = async (expression) => resultOf(await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })).value;
  const untilInPage = (what, check) =>
    until(what, () => check().catch(() => false)).catch(async (error) => {
      console.error(await run('document.body.innerText').catch(String));
      throw error;
    });
  return {
    child,
    run,
    until: (what, expression) => untilInPage(what, () => run(expression)),
    click: (label) =>
      untilInPage(`the button "${label}"`, async () => {
        const { objectId } = resultOf(await send('Runtime.evaluate', { expression: 'document' }));
        const clicked = await send('Runtime.callFunctionOn', { functionDeclaration: String(clickButton), objectId, arguments: [{ value: label }], returnByValue: true });
        return resultOf(clicked).value;
      }),
    async picture(name) {
      if (!screenshots) return;
      // Whatever slides or fades in has by then.
      await new Promise((resolve) => setTimeout(resolve, 1000));
      const { data } = await send('Page.captureScreenshot', { format: 'png' });
      fs.mkdirSync(screenshots, { recursive: true });
      fs.writeFileSync(path.join(screenshots, `${name}.png`), Buffer.from(data, 'base64'));
    },
  };
}

async function until(what, check) {
  for (const end = Date.now() + WAIT_MS; Date.now() < end; ) {
    const found = await check();
    if (found) return found;
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  throw new Error(`Waited in vain for ${what}`);
}

function exitOf(child) {
  if ((child.exitCode ?? child.signalCode) !== null) return child.exitCode ?? child.signalCode;
  return new Promise((resolve, reject) => {
    child.once('exit', (code, signal) => resolve(code ?? signal));
    child.once('error', reject);
    setTimeout(() => reject(new Error('The app did not close')), WAIT_MS);
  });
}

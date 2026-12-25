/**
 * Unpacks a portable archive the way a user would and checks that it works: the program starts,
 * sorts a small library, and serves the web page.
 *
 * Usage: node scripts/smoke-test-portable.js <archive>
 * The archive has to be for this computer's own platform.
 */
const assert = require('assert/strict');
const { execFileSync, spawn, spawnSync } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

const PORT = 5199;
const SERVER = `http://127.0.0.1:${PORT}`;

const archive = path.resolve(process.argv[2] ?? '');
const name = path.basename(archive).replace(/\.(zip|tar\.gz)$/, '');
const version = name.replace(/^book-organizer-/, '').replace(/-(win|linux|osx)-(x64|arm64)$/, '');
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'book-organizer smoke test '));
const folder = path.join(work, name);
const program = path.join(folder, process.platform === 'win32' ? 'book-organizer.exe' : 'book-organizer');

main()
  .catch((error) => {
    console.error(error);
    process.exitCode = 1;
  })
  .finally(() => fs.rmSync(work, { recursive: true, force: true, maxRetries: 10 }));

async function main() {
  unpack();
  for (const file of ['LICENSE', 'README.txt', path.join('wwwroot', 'index.html')]) {
    assert.ok(fs.existsSync(path.join(folder, file)), `${file} is missing from the archive`);
  }

  const reported = organizer('version');
  assert.equal(reported.status, 0, reported.stderr);
  assert.ok(reported.stdout.includes(version), `"version" printed ${reported.stdout}, not ${version}`);

  checkSort();
  await checkServer();
  console.log(`${name} works.`);
}

/** Windows's own tar reads zip files; the one Git puts on the PATH does not. */
function unpack() {
  const tar = process.platform === 'win32'
    ? path.join(process.env.SystemRoot ?? 'C:\\Windows', 'System32', 'tar.exe')
    : 'tar';
  execFileSync(tar, ['-xf', archive, '-C', work], { stdio: 'inherit' });
}

function checkSort() {
  const source = path.join(work, 'source');
  const destination = path.join(work, 'destination');
  const csv = path.join(work, 'books.csv');
  fs.mkdirSync(source);
  fs.mkdirSync(destination);
  fs.writeFileSync(path.join(source, 'B001.m4b'), 'audio');
  fs.writeFileSync(csv, 'Title,Author,Series Name,Series Sequence,File name\nÉtude,Ann Author,Studies,1,B001\n');

  const paths = ['--csv', csv, '--source', source, '--destination', destination];
  const refused = organizer('sort', ...paths);
  assert.equal(refused.status, 3, 'A folder no sort has used should need --new-library');

  const first = organizer('sort', ...paths, '--new-library', '--json');
  assert.equal(first.status, 0, first.stderr);
  assert.equal(JSON.parse(first.stdout).counts.new, 1);
  const sorted = path.join(destination, 'Ann Author', 'Studies', 'Book 1', 'Étude.m4b');
  assert.equal(fs.readFileSync(sorted, 'utf8'), 'audio');

  const second = organizer('sort', ...paths, '--json');
  assert.equal(second.status, 0, second.stderr);
  assert.equal(JSON.parse(second.stdout).counts.upToDate, 1);
}

async function checkServer() {
  const server = spawn(program, ['serve', '--port', String(PORT), '--data', path.join(work, 'data')], {
    cwd: work,
    stdio: 'inherit',
  });
  const closed = new Promise((resolve) => server.once('close', resolve));

  try {
    await untilHealthy(server);
    const page = await fetch(`${SERVER}/`);
    assert.equal(page.status, 200);
    assert.match(await page.text(), /<div id="root"/);
    assert.equal(organizer('health', '--url', SERVER).status, 0);
  } finally {
    server.kill();
    await closed;
  }

  assert.notEqual(organizer('health', '--url', SERVER).status, 0, '"health" should fail once the server has stopped');
}

async function untilHealthy(server) {
  for (let attempt = 0; attempt < 120; attempt++) {
    assert.equal(server.exitCode, null, 'The server stopped while starting');
    try {
      if ((await fetch(`${SERVER}/api/health`)).ok) {
        return;
      }
    } catch {
      // Not listening yet.
    }

    await new Promise((resolve) => setTimeout(resolve, 250));
  }

  throw new Error('The server did not answer within 30 seconds');
}

/** Runs one command from outside the program's own folder, as a cron job would. */
function organizer(...args) {
  return spawnSync(program, args, { cwd: work, encoding: 'utf8', timeout: 60_000 });
}

/**
 * Builds the portable archive for one platform: the backend as a single file that needs no .NET
 * installed, the web page it serves, the license and a short README.
 *
 * Usage: node scripts/build-portable.js [rid] [--version X.Y.Z] [--output folder]
 *   rid        win-x64, linux-x64, linux-arm64, osx-x64 or osx-arm64; this computer's by default
 *   --version  what the app and the archive call themselves; electron-ui/package.json's by default
 *   --output   where the archive goes; .artifacts/portable by default
 *
 * Needs the .NET SDK, and "npm ci" run in electron-ui. Prints the archive's path on its last line.
 */
const { execFileSync } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');

const RIDS = ['win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64'];

// Published beside the program for hosting inside IIS or for debugging; nothing here uses them.
const UNUSED = /^(web\.config|aspnetcorev2_inprocess\.dll|.*\.staticwebassets\..*\.json|.*\.pdb)$/;

const root = path.resolve(__dirname, '..');
const frontend = path.join(root, 'electron-ui');

try {
  main();
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}

function main() {
  const { values, positionals } = parseArgs({
    allowPositionals: true,
    options: { version: { type: 'string' }, output: { type: 'string' } },
  });

  const rid = positionals[0] ?? currentRid();
  if (!RIDS.includes(rid)) {
    fail(`Unknown platform "${rid}". Use one of: ${RIDS.join(', ')}.`);
  }

  // A file made on Windows has no execute permission to pack, so the program would not start.
  const isWindowsArchive = rid.startsWith('win-');
  if (process.platform === 'win32' && !isWindowsArchive) {
    fail(`The ${rid} archive has to be built on Linux or macOS.`);
  }

  const vite = path.join(frontend, 'node_modules', 'vite', 'bin', 'vite.js');
  if (!fs.existsSync(vite)) {
    fail('Run "npm ci" in electron-ui first.');
  }

  const version = values.version ?? require(path.join(frontend, 'package.json')).version;
  const output = path.resolve(values.output ?? path.join(root, '.artifacts', 'portable'));
  const name = `book-organizer-${version}-${rid}`;
  const work = fs.mkdtempSync(path.join(os.tmpdir(), 'book-organizer-'));

  try {
    const folder = path.join(work, name);
    fs.mkdirSync(folder, { recursive: true });

    publishBackend(rid, version, work, folder);
    run(process.execPath, [vite, 'build', '--outDir', path.join(folder, 'wwwroot'), '--emptyOutDir'], frontend);
    fs.copyFileSync(path.join(root, 'LICENSE'), path.join(folder, 'LICENSE'));
    fs.writeFileSync(path.join(folder, 'README.txt'), readme(version, isWindowsArchive));

    fs.mkdirSync(output, { recursive: true });
    const archive = path.join(output, `${name}.${isWindowsArchive ? 'zip' : 'tar.gz'}`);
    fs.rmSync(archive, { force: true });
    pack(archive, work, name);
    console.log(archive);
  } finally {
    fs.rmSync(work, { recursive: true, force: true });
  }
}

function publishBackend(rid, version, work, folder) {
  const published = path.join(work, 'publish');
  run('dotnet', [
    'publish', path.join(root, 'ManagerApi'),
    '-c', 'Release',
    '-r', rid,
    '--self-contained', 'true',
    // Kept out of the working tree, whose own bin and obj belong to the ordinary builds.
    '--artifacts-path', path.join(work, 'build'),
    '-o', published,
    '-p:Portable=true',
    '-p:PublishSingleFile=true',
    // Otherwise the few libraries that cannot be linked in would lie beside the program.
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=none',
    `-p:Version=${version}`,
  ]);

  const program = rid.startsWith('win-') ? 'book-organizer.exe' : 'book-organizer';
  if (!fs.existsSync(path.join(published, program))) {
    fail(`The build did not produce ${program}.`);
  }

  for (const file of fs.readdirSync(published).filter((entry) => !UNUSED.test(entry))) {
    fs.cpSync(path.join(published, file), path.join(folder, file), { recursive: true });
  }
}

function readme(version, isWindowsArchive) {
  const text = fs.readFileSync(path.join(__dirname, 'portable-readme.txt'), 'utf8')
    .replaceAll('\r\n', '\n')
    .replace('{{VERSION}}', version);
  return isWindowsArchive ? text.replaceAll('\n', '\r\n') : text;
}

function pack(archive, work, name) {
  if (!archive.endsWith('.zip')) {
    // Unpacked as root, the files should belong to root, not to whoever has this build user's id.
    const owner = process.platform === 'linux' ? ['--owner=0', '--group=0'] : ['--uid', '0', '--gid', '0'];
    run('tar', [...owner, '-czf', archive, '-C', work, name]);
  } else if (process.platform === 'win32') {
    // Windows's own tar, which makes zip files; the one Git puts on the PATH does not.
    const tar = path.join(process.env.SystemRoot ?? 'C:\\Windows', 'System32', 'tar.exe');
    run(tar, ['-a', '-cf', archive, '-C', work, name]);
  } else {
    run('zip', ['-rqX', archive, name], work);
  }
}

function currentRid() {
  const system = { win32: 'win', linux: 'linux', darwin: 'osx' }[process.platform];
  return `${system ?? process.platform}-${process.arch}`;
}

function run(command, args, cwd = root) {
  console.log(`> ${command} ${args.join(' ')}`);
  execFileSync(command, args, { cwd, stdio: 'inherit' });
}

function fail(message) {
  throw new Error(message);
}

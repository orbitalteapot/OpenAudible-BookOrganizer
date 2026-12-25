# Development

How to build, run, test and release the organizer from its source code. To only use it, see the
[install guide](install.md).

- [What you need](#what-you-need)
- [Where things are](#where-things-are)
- [Run it](#run-it)
- [Test it](#test-it)
- [A demo library](#a-demo-library)
- [Pictures](#pictures)
- [Build installers](#build-installers)
- [Release a version](#release-a-version)

## What you need

- The [.NET SDK](https://dotnet.microsoft.com/download), version 10
- [Node.js](https://nodejs.org), version 24, as used for the releases

Then get the code and the packages of the web page:

```sh
git clone https://github.com/orbitalteapot/OpenAudible-BookOrganizer.git
cd OpenAudible-BookOrganizer
cd electron-ui && npm ci && cd ..
```

Every command below is run in the repository's folder, unless it changes to another first.

## Where things are

| Folder | What is in it |
| --- | --- |
| `AudioFileSorter` | The sorter: reads the export, plans where each book goes, copies and moves files, keeps the record. It knows nothing of the web. |
| `ManagerApi` | The backend around it: web API, settings, automatic sorting, and the command line (`Cli`) |
| `AudioFileSorter.Tests` | Tests for both |
| `electron-ui/src` | The page, in React |
| `electron-ui/electron` | The desktop app around the page: window, tray, updates, and starting the backend |
| `docker` | What the container runs at the start, and a test of the image. The `Dockerfile` is in `ManagerApi`. |
| `packaging` | The server's installers for Windows, macOS and Linux |
| `scripts` | Portable archives, the demo library and the pictures |
| `install.sh`, `install.ps1` | The install scripts |

All editions run the same backend. The desktop app starts it on a free port that only its own computer can reach. The
server and the container serve the page from it.

The rules for what may happen to a person's files are written beside the code that keeps them:

- `SortPlanner.cs` decides where each book goes. It writes nothing.
- `SortAudioFiles.cs` and `DestinationFiles.cs` carry that out. A preview runs the same decisions without writing.
- `LibraryManifest.cs` is the `.openaudible-organizer` record.
- `SortScheduler.cs` and `LibraryWatch.cs`, in `ManagerApi/Services`, decide when an automatic sort starts.

[How it works](how-it-works.md) says the same from the outside. Change it along with the code.

## Run it

**The desktop app.** This starts the page, the app and the backend:

```sh
cd electron-ui
npm run dev
```

The first run downloads Electron, over 100 MB.

**The page in a browser.** Start the backend in one terminal:

```sh
dotnet run --project ManagerApi -- serve --data .artifacts/data
```

and the page in another, then open <http://localhost:5173>:

```sh
cd electron-ui
npx vite
```

`--data` keeps your choices between runs. `.artifacts` is not checked in.

**The command line.** Everything after `--` goes to the program:

```sh
dotnet run --project ManagerApi -- help
```

To have the desktop app use a backend you started yourself, set `OABO_BACKEND_URL` to its address, such as
`http://127.0.0.1:5123`. This only works in a development build.

The desktop app does not pass on the settings meant for servers, such as `CSV_PATH` and `SORT_SCHEDULE`. To try those,
start the backend yourself.

## Test it

```sh
dotnet test OpenAudibleBookManager.sln
```

```sh
cd electron-ui
npm test
```

The sorter's tests run on Windows and Linux in CI, because the two treat file names differently. A change to
what happens to files needs a test that shows it, and best of all one that shows what is left alone.

These test what people download. Most need the thing itself built first:

| Command | What it tries |
| --- | --- |
| `node scripts/smoke-test-portable.js <archive>` | Unpacks a portable archive, sorts with it, and opens the page |
| `node scripts/smoke-test-desktop.js <program>` | The installed desktop app: opens it, sorts with a click, closes it and opens it again. Changes the app's settings on that computer. |
| `docker/smoke-test.sh <image>` | The Docker image: as a server, as a command, as an ordinary user. Needs `curl` and `jq`. |
| `packaging/test-install.sh` | `install.sh`, with a made-up release and a made-up home folder. Linux only. |
| `packaging/linux/test-package.sh <package>` | Installs, updates and removes a `.deb` or `.rpm` |
| `packaging/macos/test-pkg.sh`, `packaging/windows/test-setup.ps1` | The same for macOS and Windows |

The last three change the computer they run on. Use a machine you can throw away, as CI does.

CI also checks the shell scripts with `shellcheck`, the workflows with `actionlint`, and the Compose file.

## A demo library

To try the organizer without your own books, make a library of 46 made-up recordings of public domain books:

```sh
node scripts/demo/make-demo.js .artifacts/demo --no-covers
```

The folder must be new or empty. It gets `books.csv` and `books.json`, a folder `books` with a second of silence for each
book, and some PDFs. Five books have no file, so you can see what "not downloaded" looks like.

- Leave out `--no-covers` to have covers drawn as well. That needs Playwright; see below.
- Add `--full-size` for files as large as real ones. A sort then copies about 10 GB.

## Pictures

The pictures in `docs/images` are made by scripts, each in a light and a dark version. Do not edit them by hand.

They need a few tools that are not part of the project:

```sh
npm install --no-save playwright fontkit svgo
npx playwright install chromium
```

**Screenshots** come from the real app. The script builds it, starts it on the demo library, sorts a few times and
photographs each page. It needs about 3 GB of free space while it runs.

```sh
node scripts/screenshots/take-screenshots.js --version 4.0.0         # all of them, showing this version
node scripts/screenshots/take-screenshots.js --version 4.0.0 --only sort,preview
```

**Illustrations** are drawn by code:

```sh
node scripts/screenshots/draw-illustrations.js
```

Both take `--output <folder>` to write somewhere else. The app's icons are made by `npm run icons` in `electron-ui`.

If you add a picture to a page, give both versions and describe it in the `alt` text:

```html
<picture><source media="(prefers-color-scheme: dark)" srcset="images/sort-dark.png">
  <img src="images/sort-light.png" alt="What the picture shows, in words.">
</picture>
```

## Build installers

You only need this to try an installer. Releases are built on GitHub.

**Desktop app.** Run these in `electron-ui`. The result is in `electron-ui/release`.

| Command | What you get |
| --- | --- |
| `npm run dist:win` | The Windows installer |
| `npm run dist:linux` | The AppImage, `.deb` and `.rpm` |
| `npm run dist:mac-arm`, `npm run dist:mac-x64` | The `.dmg` for Apple silicon or Intel. Needs a Mac. |

**Server, portable.** This makes the archive for your own computer. Name another, such as `win-x64`, to build for that
one:

```sh
node scripts/build-portable.js
```

The archives are in `.artifacts/portable`.

**Server, installers.** These are made out of the portable archives:

```sh
packaging/build-server-packages.sh 4.0.0 .artifacts/portable .artifacts/packages     # Windows, .deb and .rpm; on Linux
packaging/macos/build-pkg.sh <archive> .artifacts/packages                           # .pkg; on a Mac
```

The first needs `makensis`, [`nfpm`](https://nfpm.goreleaser.com) and `unzip`, and archives with the same version as the
one you give. Set it with `--version` when you build them.

**Docker image:**

```sh
docker build --file ManagerApi/Dockerfile --tag book-organizer:dev .
```

A copy without a version number, such as from `dotnet run` or this command, does not look for new versions.

## Release a version

1. **Write the release notes** in `.github/release-body.md`, for that version: what is new, what changes for people who
   update, and the file names in the download table. Pre-releases use `.github/release-body-beta.md`. The files are
   published as they are, so nothing is filled in. Pictures need full addresses, as release notes are shown outside the
   repository. The app shows the start of the notes as plain text, up to 4,000 characters, so put what
   matters first.
2. **Take the screenshots again** if the app looks different now.
3. **Check that CI passes** on `main`.
4. **Start the release:** on GitHub, **Actions > Release > Run workflow**, with the version, such as `4.0.0`. Pushing a tag
   with that name does the same.

The workflow then does the rest:

1. It runs all tests, and only then makes the tag.
2. It builds the desktop installers, the server's archives and installers, and the Docker image, and tries out what it
   can.
3. `packaging/gather-release.sh` checks that every expected file is there, and nothing else. It writes
   `SHA256SUMS.txt`.
4. When all of that has worked, it publishes the Docker image and the release with all files.

If a run fails, start it again with the same version. The tag may already be there, as long as it points at the same
commit.

**Pre-releases.** A version with a hyphen, such as `4.1.0-beta.1`, is published as a pre-release. The Docker tags `latest`
and `4.1` do not move, the install scripts do not pick it up, and the app only offers it to people who already run a
pre-release.

**Signing.** Nothing is code-signed. That is why Windows and macOS [warn about the downloads](install.md#warnings-you-will-see),
and why the desktop app on macOS cannot install its own updates.

If you add, remove or rename a file of the release, change all of these: `packaging/gather-release.sh`, the install
scripts, the release notes, the [README](../README.md) and the [install guide](install.md).

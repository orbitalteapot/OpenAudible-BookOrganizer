Sorts the audiobooks you downloaded with OpenAudible into folders by author, series and book. Version 4 shows you what a
sort will do before it does it, sorts new books as they arrive, and installs on a server with or without Docker.

**4.0.1 fixes problems in 4.0.0.** Update if you use that version. If you use version 3, read
[what changes for you](#coming-from-version-3) below. Your settings and your sorted library carry over.

## Fixed in 4.0.1

- **Books in subfolders are found.** If OpenAudible sorts your books into folders, the organizer said "Not found". It now
  looks where the export says each book is.
- **No sort without new books.** With **When new books arrive**, exporting the same list again started a sort. Now only a
  different list does. After you update, books in subfolders that were not found before count as new, so they are sorted once.
- **A full disk** is told of once, instead of once for each book. **Preview** warns when there may not be enough room, and a
  sort that left books out no longer says "Sort complete".
- **Two books with the same ASIN** in the export took each other's place in the library. Now the one that is there stays, and
  **Problems** names the other.
- **Files you changed yourself.** In a library from version 3, or one whose record was deleted, a new download could replace a
  file you had changed. Now the older file is kept beside it, as in `Title.m4b.previous`.
- **`&amp;` in titles** is read as `&`. A folder with that in its name is renamed at the next sort.
- Symbolic links in the source folder and Excel exports are now named as what they are.

<picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/orbitalteapot/OpenAudible-BookOrganizer/4.0.1/docs/images/library-dark.png">
<img src="https://raw.githubusercontent.com/orbitalteapot/OpenAudible-BookOrganizer/4.0.1/docs/images/library-light.png" alt="The Library page with 46 audiobooks shown as covers, a search field, and filters for downloaded books, authors, genres and languages.">
</picture>

## What is new in version 4

**See it before you sort**

- **Preview** lists every book that is new, updated or moved, with its folder and how much will be copied. It changes
  nothing.
- **Four folder layouts.** Choose whether folders are named by number, by title or both. Switching moves your books instead
  of copying them again.
- **Covers and details.** If you like, a sort puts the cover picture and an `.opf` file with author, narrator, series and
  description beside each book.

**Sort on its own**

- **When new books arrive** sorts a couple of minutes after the last download has finished.
- **On a schedule** now also takes a time of day, every day or every week.
- **A sort starts only when its time has come.** Turning this on or changing it never starts one.
- **History** keeps the last 100 sorts, with the problems of each.

**A new look**

- Browse your books as covers, as a list, or as series with a gap where a number is missing.
- See which books are in your export but not downloaded.
- The page fits a phone, and JSON exports are read as well as CSV.

**Run it where you like**

- **Installers for a server without Docker,** for Windows, macOS and Linux. They bring the web page and a command line,
  `book-organizer`, and can keep it running in the background.
- **Docker on ARM.** The image now also runs on 64-bit ARM computers.
- **A password** for the web page, with `OABO_PASSWORD`.
- **Updates.** The app says when there is a new version. The desktop app on Windows and Linux can install it for you.
- **For your scripts:** a documented web API, and messages to Slack, Discord or another service after a sort.

**Safer with your files**

- The organizer now remembers a checksum of each book it copies. If you changed that file in the library, a new
  download never overwrites it, wherever in the file your change is.
- If a drive goes away in the middle of a sort, the sort stops instead of filling the disk under it.

<picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/orbitalteapot/OpenAudible-BookOrganizer/4.0.1/docs/images/preview-dark.png">
<img src="https://raw.githubusercontent.com/orbitalteapot/OpenAudible-BookOrganizer/4.0.1/docs/images/preview-light.png" alt="A preview: 9 new books, 1 updated, 2.7 GB to copy, with a list that shows the folder each book would go to and its size.">
</picture>

## Coming from version 3

- **Automatic sorting no longer starts at once.** In version 3, turning it on started a sort right away. Now it waits for
  its time, or for the next new book. To sort now, press **Start sorting**.
- **`SORT_INTERVAL` still works.** The new `SORT_SCHEDULE` can do more: `changes`, `6h`, `daily 03:00` or
  `weekly sunday 03:00`. If both are set, `SORT_SCHEDULE` is used.
- **Uninstalling keeps your settings.** The Windows desktop app used to delete them. Now they stay, in
  `%APPDATA%\openaudible-book-organizer`, until you delete them yourself.
- **`docker-compose.yml` uses the ready-made image** instead of building one. Your old file keeps working.
- **`PUID` and `PGID` decide who the sorted books belong to in Docker.** Without them, it works as root, as before. If you
  set them, first give the library to that user once: `sudo chown -R 1000:1000 /path/to/your/library`.
- **Your folder layout stays the same.** It is now called **Book number**.
- **The first sort may move a few books.** Books by one author that share a short title get their full titles instead of
  `(2)` and `(3)`, and series numbers such as `.5`, `1,5` or `1 - 3` are now read as meant. A ` (2)` that no longer tells two
  books apart is dropped. If you sorted with version 3.1.2 or older, books that lie loose in an author's folder get folders
  of their own. An automatic sort does this too, so press **Preview** soon after updating to see what moves.
- **If you changed files in your library yourself,** such as their tags, choose **Verify contents** for your first sort.
  It finds the ones you changed and leaves them alone.
- **If the page in your browser still looks like version 3,** reload it. The browser may have kept the old one.
- **The page no longer opens inside a frame.** If a home dashboard shows it that way, use a link instead.
- **The desktop app needs macOS 13 or newer.** On an older Mac, version 3 keeps working.

To update the desktop app from version 3, download the new one below and install it over the old one. On Windows, do
not uninstall version 3 first: its uninstaller deletes your settings. On Linux, quit version 3 first, with
**Quit** in its title bar or its tray icon: while it runs, opening the new one only brings the old one back. The
[Docker guide](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/docker.md#upgrade-from-3x) has the steps for a container.

## Download

**Desktop app,** with a window of its own. It needs Windows 10 or newer, or macOS 13 Ventura or newer:

| Your computer | File |
| --- | --- |
| Windows | `OpenAudible-Book-Organizer-4.0.1-windows-x64.exe` |
| Mac with Apple silicon | `OpenAudible-Book-Organizer-4.0.1-macos-arm64.dmg` |
| Mac with an Intel processor | `OpenAudible-Book-Organizer-4.0.1-macos-x64.dmg` |
| Debian, Ubuntu | `OpenAudible-Book-Organizer-4.0.1-linux-amd64.deb` |
| Fedora and others with `dnf` | `OpenAudible-Book-Organizer-4.0.1-linux-x86_64.rpm` |
| Any other Linux | `OpenAudible-Book-Organizer-4.0.1-linux-x86_64.AppImage` |

**Server,** a web page and a command line, without Docker:

| Your computer | File |
| --- | --- |
| Windows | `book-organizer-4.0.1-windows-x64-setup.exe` |
| Mac with Apple silicon | `book-organizer-4.0.1-macos-arm64.pkg` |
| Mac with an Intel processor | `book-organizer-4.0.1-macos-x64.pkg` |
| Debian, Ubuntu | `book-organizer-4.0.1-linux-x64.deb`, or `book-organizer-4.0.1-linux-arm64.deb` for ARM |
| Fedora and others with `dnf` | `book-organizer-4.0.1-linux-x64.rpm`, or `book-organizer-4.0.1-linux-arm64.rpm` for ARM |

**Server, without installing.** Unpack it and run it:

| Your computer | File |
| --- | --- |
| Windows | `book-organizer-4.0.1-win-x64.zip` |
| Mac with Apple silicon | `book-organizer-4.0.1-osx-arm64.tar.gz` |
| Mac with an Intel processor | `book-organizer-4.0.1-osx-x64.tar.gz` |
| Linux | `book-organizer-4.0.1-linux-x64.tar.gz`, or `book-organizer-4.0.1-linux-arm64.tar.gz` for ARM |

**Or let a script do it.** It downloads the server, checks it, and asks what it needs to know. On macOS and Linux:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1 | iex
```

**Docker.** Start from [docker-compose.yml](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docker-compose.yml), or answer "Docker" in the script for macOS and
Linux. There is no hyphen between "book" and "organizer" in the name of the image:

```sh
docker pull ghcr.io/orbitalteapot/openaudible-bookorganizer:4.0.1
```

### These files are not code-signed

Your system will say that it does not know who made them.

- **Windows** may show "Windows protected your PC". Choose **More info**, then **Run anyway**.
- **macOS** refuses to open the file the first time. Then open **System Settings > Privacy & Security** and choose
  **Open Anyway**.

`SHA256SUMS.txt` holds the checksum of every file, so you can see that yours is complete and unchanged. The install scripts
check it for you. The [install guide](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/install.md#warnings-you-will-see) has the details.

## Guides

[Read me](https://github.com/orbitalteapot/OpenAudible-BookOrganizer#readme) ·
[Install](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/install.md) ·
[Docker](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/docker.md) ·
[Automation](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/automation.md) ·
[Command line](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/command-line.md) ·
[Web API](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/api.md) ·
[How it works](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/how-it-works.md) ·
[Troubleshooting](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/4.0.1/docs/troubleshooting.md)

<div align="center">

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner-dark.svg">
  <img src="docs/images/banner-light.svg" width="830" alt="OpenAudible Book Organizer">
</picture>

**Turn the pile of audiobooks OpenAudible downloads into a tidy library, one folder per book, without touching the originals.**

[![CI](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/orbitalteapot/OpenAudible-BookOrganizer)](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest)
[![License: GPL-3.0](https://img.shields.io/github/license/orbitalteapot/OpenAudible-BookOrganizer)](LICENSE)

[Install](#choose-how-to-run-it) · [First sort](#your-first-sort) · [Automatic sorting](#automatic-sorting) · [What it never does](#what-it-never-does-to-your-files) · [Guides](#guides)

</div>

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/library-dark.png">
  <img src="docs/images/library-light.png" alt="The Library page: book covers in a grid, with a search field, filters for author, genre and language, and counts of downloaded and not downloaded books.">
</picture>

## What it does

OpenAudible can export a list of your books. This app reads that list, finds each book's file, and copies it into
folders by author, series and number. Your audiobook player or library server gets a clean folder to read, and
OpenAudible's own folder stays as it was.

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/before-after-dark.svg">
  <img src="docs/images/before-after-light.svg" width="830" alt="Before: five audiobook files loose in one folder. After: the same files in folders by author, then series, then book number, such as Arthur Conan Doyle, Sherlock Holmes, Book 1.">
</picture>

Sort again whenever you have new books. Only new and changed books are copied; the rest is left alone.

## Choose how to run it

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/editions-dark.svg">
  <img src="docs/images/editions-light.svg" width="830" alt="Three editions. Desktop: an app with a window and a tray icon. Server: a web page and a command line. Docker: the same web page, in a container.">
</picture>

All three sort books in exactly the same way. Pick the one that fits the computer your books are on.

| | Desktop app | Server, without Docker | Docker |
| --- | --- | --- | --- |
| **Good for** | The computer you use OpenAudible on | A computer that is always on, or anyone who likes a command line | A NAS or server that already runs containers |
| **You use it in** | Its own window | A web browser, or a terminal | A web browser, or a terminal |
| **Runs on** | Windows 10 or newer, macOS 13 or newer, Linux | Windows, macOS, Linux | Anything that runs Linux containers |
| **Processor** | 64-bit Intel or AMD; Apple silicon on a Mac | The same, and 64-bit ARM on Linux | 64-bit Intel, AMD or ARM |
| **Needs first** | Nothing on most systems | Nothing on most systems | Docker with Docker Compose |

### Desktop app

Download the file for your computer from the
[latest release](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest).

| Your computer | File | Then |
| --- | --- | --- |
| Windows | `OpenAudible-Book-Organizer-<version>-windows-x64.exe` | Run it |
| Mac with Apple silicon | `OpenAudible-Book-Organizer-<version>-macos-arm64.dmg` | Open it and drag the app to Applications |
| Mac with an Intel processor | `OpenAudible-Book-Organizer-<version>-macos-x64.dmg` | Open it and drag the app to Applications |
| Debian, Ubuntu | `OpenAudible-Book-Organizer-<version>-linux-amd64.deb` | `sudo apt install ./<file>` |
| Fedora and others with `dnf` | `OpenAudible-Book-Organizer-<version>-linux-x86_64.rpm` | `sudo dnf install ./<file>` |
| Any other Linux | `OpenAudible-Book-Organizer-<version>-linux-x86_64.AppImage` | `chmod +x <file>`, then run it |

### Server, without Docker

The same organizer as a web page and a command, `book-organizer`. On macOS and Linux, run this in a terminal. It
installs into your home folder without administrator rights, and asks whether to keep running in the background:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --server
```

On Windows, run this in PowerShell:

```powershell
irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1 | iex
```

Then open <http://127.0.0.1:5123>. If you would rather download an installer, the
[latest release](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest) has a setup for Windows, a
`.pkg` for macOS, `.deb` and `.rpm` packages for Linux, and plain archives. Their names start with
`book-organizer-<version>`. With the Windows setup and the Linux packages, the background
service has an account of its own, which you first have to let into your folders, on [Windows](docs/install.md#let-the-service-into-your-folders) and on
[Linux](docs/install.md#linux).

### Docker

This asks for your folders, writes a `docker-compose.yml`, starts the container and says where to open the page:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --docker
```

To do it by hand, start from [docker-compose.yml](docker-compose.yml): change the three `/path/to/...` folders, set `PUID`
and `PGID` to your own numbers, which the command `id` shows, and put your export in `data` as `books.csv`. If you have no
folder `art` beside OpenAudible's `books`, take its entry out, or the container does not start. Then run
`docker compose up -d` and open <http://localhost:5123>. The image is
`ghcr.io/orbitalteapot/openaudible-bookorganizer`, with no hyphen between "book" and "organizer". The
[Docker guide](docs/docker.md) covers every setting, and libraries on a USB disk or a network share.

### These builds are not code-signed

Signing certificates cost money every year, so your system will warn you about files you download from here:

- **Windows** may show "Windows protected your PC". Choose **More info**, then **Run anyway**. If it then asks for
  permission, it calls the publisher unknown. On some Windows 11 computers, Smart App Control blocks the file
  altogether. The install guide says what you can do then.
- **macOS** refuses to open the app the first time. After that, open **System Settings > Privacy & Security** and choose
  **Open Anyway**. The [install guide](docs/install.md#warnings-you-will-see) says what to do when that is not offered.

Every release lists the checksums of its files in `SHA256SUMS.txt`, and the install scripts check their downloads
against it. If you prefer, [build it yourself](docs/development.md).

## Your first sort

1. **Export your book list.** In OpenAudible, choose **File > Export Book List** and save it as a CSV file.
   A JSON export works too.
2. **Open the export.** Press **Choose export…** on the **Library** page. Your books appear, and nothing
   has been copied yet.
3. **Choose two folders.** On the **Sort** page, the **source folder** is where OpenAudible keeps your
   downloaded books. The **destination folder** is where the sorted library goes. It has to be outside the
   source folder.
4. **Press Preview.** It lists what a sort would do with each book, and changes nothing.
5. **Press Start sorting.** You can cancel at any time; the books already copied are complete, and the next
   sort continues from there.

In Docker, steps 2 and 3 are done: the export and the folders come from `docker-compose.yml`.

After buying more books, export over the same file and sort again, or let
[automatic sorting](#automatic-sorting) do it.

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/preview-dark.png">
  <img src="docs/images/preview-light.png" alt="A preview: 9 new books, 1 updated, 2.7 GB to copy, with a list that shows the folder each book would go to and its size.">
</picture>

## Features

- **Browse your library** as covers, a list or series. Search by title, author, series or narrator, and
  filter by author, genre or language. Select a book for its details and the folder it goes to.
- **See what is missing.** "Not downloaded" shows books that are in your export but have no file in the source
  folder. The Series view leaves a gap for each number missing before the highest one you own. The app only knows
  your export, so it cannot tell you about later books in a series.
- **Preview before you sort**, with every new, updated and moved book and its folder.
- **Keep up with new versions.** When you download a changed edition of a book, the sorted copy is replaced.
  **Verify contents** compares every byte when you want to be certain.
- **Add covers and details.** If you like, a sort puts the cover picture and a small `.opf` file with the author,
  narrator, series and description beside each book. A companion PDF that is in your export always comes along.
- **Go easy on slow drives.** The **Gentle** copy speed copies one book at a time, for network drives and USB disks.
- **Look back.** The History page keeps the last 100 sorts, and says which books were not found or could not
  be copied, and why.
- **Script it.** The server and Docker editions have a [command line](docs/command-line.md), a
  [web API](docs/api.md) and [messages to Slack, Discord or another webhook](docs/automation.md) after a sort.

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/series-dark.png">
  <img src="docs/images/series-light.png" alt="The Series view: each series is a shelf of book spines in order, with a dashed gap where a number is not in the library.">
</picture>

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/details-dark.png">
  <img src="docs/images/details-light.png" alt="The details of The Hound of the Baskervilles beside the library: its cover, series, narrator, duration, description, and that its file is downloaded.">
</picture>

### Opening the page from your phone or another computer

The web page fits a phone too. The install scripts and packages let only the computer it runs on open the page, unless
you choose otherwise. The `docker-compose.yml` in this repository opens it to your whole network. Before you let others
in, set a password with `OABO_PASSWORD`, as the [install](docs/install.md#open-the-page-from-other-devices) and
[Docker](docs/docker.md#who-can-open-the-page) guides show. The
password is sent without encryption, so keep to a home network you trust, or put HTTPS in front.

## Automatic sorting

Choose on the **Automation** page when books are sorted:

| Choice | A sort starts |
| --- | --- |
| **Only when I press Start** | Never by itself. |
| **When new books arrive** | When the export has other books or names than before, or there is a new or changed book in the source folder, and nothing has changed for two minutes since. |
| **On a schedule** | Every few hours, or every day or week at the time you set. |

A sort starts only when its condition is met. Choosing or changing any of these never starts one; for that there
is **Start sorting**.

The desktop app sorts while it is open. Turn on **Keep running in the background** to have it carry on in the
system tray after you close the window, and **Start when I sign in** to have it start with your computer. The
[automation guide](docs/automation.md) has the rest, including missed sorts and retries.

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/automation-dark.png">
  <img src="docs/images/automation-light.png" alt="The Automation page asks when books should be sorted. When new books arrive is chosen, and under it: Waiting for new books. Checked just now.">
</picture>

## Folder layouts

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/folder-layouts-dark.svg">
  <img src="docs/images/folder-layouts-light.svg" width="830" alt="The four layouts for the same book. Book number: Arthur Conan Doyle, Sherlock Holmes, Book 1. Number and title: Book 1 - A Study in Scarlet. Series and title: Sherlock Holmes, A Study in Scarlet. Author and title: Arthur Conan Doyle, A Study in Scarlet. A book outside a series always goes in Author/Title.">
</picture>

**Book number** is the one you start with. You can switch at any time: the next sort moves the books it has sorted
to their new folders instead of copying them again, and switching back moves them back.

## What it never does to your files

- **It never changes OpenAudible's folder.** Files there are only read: never moved, renamed or deleted.
- **It never replaces a file it cannot account for.** In your library, a file is moved or replaced only when it is
  provably that book's copy. Anything else stays where it is, and an audiobook in the way is named under
  **Problems**.
- **It never overwrites an audiobook you edited** in your library. Yours stays, and the next sort puts a fresh copy
  [in a folder beside it](docs/how-it-works.md#if-you-change-files-in-the-library-yourself).
- **It never leaves half a book in place of a whole one.** A new copy is finished first, then takes its place.
- **It never starts a second library because a drive is unplugged.** If the library's folder is missing, or has lost the
  record that earlier sorts left in it, **Start sorting** asks you first or tells you what to check. Automatic sorts wait,
  and try again every 15 minutes.
- **It never reports on you.** Once a day it asks GitHub whether there is a new version, which you can turn off. That
  request says nothing about you or your library.

A re-released book does replace the older sorted copy, so keep the old one somewhere else if you want both. The
small `.openaudible-organizer` file in your library records which book is in which folder; leave it there.
[How it works](docs/how-it-works.md) explains all of this in detail.

## Updating

When there is a new version, a quiet line in the app says so. Nothing is downloaded until you ask for it. Your
settings, your history and your books stay as they are.

- **Desktop app:** open that line and press **Update now**. On macOS, download the new version from the release page and
  install it over the old one.
- **Server:** run the install command again, or install the newer package over the old one.
- **Docker:** run `docker compose pull && docker compose up -d` in the folder with your `docker-compose.yml`.

**From version 3,** your settings and your library carry over too, but the steps are different:

- **Desktop app:** download the new version and install it over the old one. On Windows, do not uninstall version 3 first:
  its uninstaller deletes your settings. On Linux, quit version 3 first.
- **Docker:** the old `docker-compose.yml` builds the image itself, so `pull` does nothing. Replace its `build:` lines
  as the [Docker guide](docs/docker.md#upgrade-from-3x) shows.
- **After that,** press **Preview** before the first sort. It may move [a few books](docs/how-it-works.md#libraries-sorted-by-version-3).

## Guides

| Guide | What is in it |
| --- | --- |
| [Install](docs/install.md) | Every installer, background service, opening the page from other devices, uninstalling |
| [Docker](docs/docker.md) | Compose file, all settings, file ownership, USB disks and network shares |
| [Automation](docs/automation.md) | When sorts start, missed sorts and retries, webhooks |
| [Command line](docs/command-line.md) | Every command and option, exit codes, scheduled jobs |
| [Web API](docs/api.md) | Endpoints for your own scripts |
| [How it works](docs/how-it-works.md) | How books are matched, named, compared and moved |
| [Troubleshooting](docs/troubleshooting.md) | Messages you may see, and what to do about them |
| [Development](docs/development.md) | Building, testing and releasing |

## Contributing

Found a bug, or missing something? [Open an issue](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/issues).
Pull requests are welcome too: see [CONTRIBUTING.md](CONTRIBUTING.md) and the [development guide](docs/development.md).

## License and credits

Free software under the [GNU General Public License, version 3](LICENSE).

[OpenAudible](https://openaudible.org) is a separate program, and not part of this project. The interface uses the
Literata and Hanken Grotesk typefaces (SIL Open Font License) and Lucide icons (ISC License). The books in the pictures
are public domain works; their covers were drawn for this project, and the recordings are made up.

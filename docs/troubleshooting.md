# Troubleshooting

Find the message you see, or start with what is wrong. If nothing here helps,
[open an issue](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/issues) with your version (at
the bottom of the sidebar), how you installed it, and the exact message.

- [Before it runs](#before-it-runs)
- [The page does not open](#the-page-does-not-open)
- [The export](#the-export)
- [Folders](#folders)
- [Books that are not found, or fail](#books-that-are-not-found-or-fail)
- [Books in the wrong place, or twice](#books-in-the-wrong-place-or-twice)
- [Automatic sorting](#automatic-sorting)
- [Settings and updates](#settings-and-updates)
- [Where the log is](#where-the-log-is)

## Before it runs

**"Windows protected your PC", or macOS will not open it.** The downloads are not code-signed. The
[install guide](install.md#warnings-you-will-see) says what to press, and how to check a download.

**Windows 11: "Smart App Control blocked an app".** It blocks many programs that are not code-signed, and has no button to
run them anyway. The [install guide](install.md#warnings-you-will-see) says what you can do.

**Linux: "Couldn't find a valid ICU package", or the desktop app says "Book Organizer didn't start".** Install your
distribution's ICU library: `libicu` on Fedora, `libicu-dev` on Debian and Ubuntu. The `.deb` and `.rpm` packages bring it
along; the AppImage and the plain archives do not.

**Linux: the desktop app's file window closes and nothing is chosen** when you double-click a file or press Enter. Select
the file and press **Open**. To cure it, install `xdg-desktop-portal-gtk` and start the app again.

**Alpine Linux.** The program does not run there. Use [Docker](docker.md).

**"Another copy of the Book Organizer is already using … settings.json".** Two copies cannot share settings. Close the
other one, or use the page it already serves. Often it is the background service. The exit code is 75.

## The page does not open

1. **On the same computer,** open <http://127.0.0.1:5123>. If that fails, the organizer is not running. Ask it with
   `book-organizer health`, and look in the [log](#where-the-log-is). In Docker, `docker ps` shows whether the container is
   up.
2. **From another device,** the organizer has to be [opened to your network](install.md#open-the-page-from-other-devices)
   first, and a firewall has to let TCP port 5123 through. Use the computer's own name or address, not `127.0.0.1`.
3. **If you get "This organizer does not answer to the name …",** add that name to `ALLOWED_HOSTS` and restart it, or
   open the page by its IP address.
4. **If another program uses port 5123,** choose another port: `--port` on the command line, [`ASPNETCORE_URLS`](install.md#open-the-page-from-other-devices) for a
   background service, or the first number in `"5123:5123"` in `docker-compose.yml`.

**It asks for a password you do not know.** The user name is `admin`, unless `OABO_USERNAME` says otherwise. The
password is the `OABO_PASSWORD` that was set for the server. The [install guide](install.md#where-your-settings-are)
says where it is kept. With Docker set up by the script, it is in the file `.env` beside `docker-compose.yml`.

## The export

**"This file does not look like an OpenAudible export".** It is another file, or it was saved again by another program
with other column names. In OpenAudible, export with **File > Export Book List**, and choose that file.

**"This is an Excel file".** OpenAudible can save the book list as CSV, JSON or Excel. Export it again as CSV or JSON.

**"The export is not saved as UTF-8, as OpenAudible saves it, so it was read as Windows text".** A spreadsheet program may
have saved it again. Check that accented letters look right in the Library before you sort, or export again.

**"Some letters in the export are damaged".** Export again before you sort. Otherwise books with those letters get folders
with damaged names.

**New books do not show up.** The Library shows what is in the export. Export again in OpenAudible, over the same file,
and press **Reload**.

## Folders

**"The destination folder does not exist. Is the drive connected?"** Connect the drive, or wait for the network share, and
try again. If the folder is meant to be new, press **Start sorting** and choose **Create folder and sort**. In the web
page's folder window, **New folder** names one that does not exist yet. When the folders are set outside the page, as in
Docker, create it yourself.

**"The destination folder … no longer holds the .openaudible-organizer file earlier sorts left in it".** Most often, the
drive or share is not connected, and an empty folder is in its place. Look in the folder: are your books there?

- If they are not, connect the drive. Automatic sorts go on by themselves.
- If you emptied the folder, or deleted that file, press **Start sorting** and choose **Sort into it anyway**.

**"The destination folder cannot be the source folder or a folder inside it."** Choose a folder outside the one
OpenAudible uses. This also counts when a link leads there.

**"Cannot write to the destination folder".** The organizer may not write there.

- As a Windows service or from a Linux package, it has an account of its own, which you have to let into your folders:
  see [Windows](install.md#let-the-service-into-your-folders) or [Linux](install.md#linux).
- In Docker, `PUID` and `PGID` have to be a user who may write there. See the [Docker guide](docker.md).
- On a Mac, open **System Settings > Privacy & Security > Files and Folders**, and allow it.

**"The organizer has no permission to open …", or it does not see a folder that is there.** The same accounts apply to
reading. On the server's page, the folders are those of the computer the organizer runs on. In a container, they are the paths inside the container, such as
`/source`. A Windows service does not know drive letters of network drives: write `\\server\share\folder`.

**The Sort page shows the folders but will not let you change them.** They are set outside the page, with `CSV_PATH`,
`SOURCE_PATH` and `DESTINATION_PATH`, or with options of `serve`. In Docker, that is how `docker-compose.yml` does it. Change
them there.

**"Another sort is already running for this destination folder."** The desktop app, a server, a container or a command
line is sorting into the same library. Wait for it to finish.

## Books that are not found, or fail

**"No audio file for this book in the source folder".** The book is in your export, but not downloaded, or it is somewhere
else. Check that the source folder is the one that holds the `.m4b` or `.mp3` files. If all books are missing, it is the
wrong folder. If you moved books, or had OpenAudible sort them into folders, export again: the export says where each one is.

**"The disk with your library is full".** Books that did not fit count as **Failed**. The rest are sorted, and nothing is
left half done. Make room, or choose another destination, and sort again. **Preview** tells you beforehand when there may
not be enough room.

**"… is a symbolic link, and only the file itself is copied".** Put the file itself in the source folder in place of the
link.

**"The export lists … under the same ASIN or key, so the two are taken for one book".** Only one of the two is in your
library. If they are different books, correct the ASIN of one in OpenAudible and export again.

**"The book's file in the source folder is empty".** OpenAudible is still downloading or converting it. Sort again later.

**"The file in the source folder changed while it was being copied".** The same. It is copied again at the next sort.

**"The copy at … differs from the download, and may have been changed since it was put there".** There is a new download,
but the file in your library is not the one the organizer put there. It will not overwrite it. If you do not need that
file, delete it and sort again.

**"A different file is already at …, and it is not on record as this book's".** Another file has the name this book
needs. If it is an old copy, delete it and sort again.

**"The copy at … could not be read, so it was left as it is".** The file in your library is open in another program, or
you have no permission to read it. Do not delete it. Close the program or correct the permission, and sort again.

**"Not sorted yet: its folder … still holds files of another book".** That other book could not be moved out. **Problems**
says why. Put that right and sort again.

**"Could not copy the file".** The rest of the message is from your system. Common reasons are a drive that went
away, or a file that is open in another program.

**"Replaced by the new download, and kept as ….previous".** Version 3 put too little on record to tell whether you had
changed that file, so the old one is kept beside the new one, once. If you did not change it, delete it.

**"The sort was stopped, as the destination folder … no longer holds the .openaudible-organizer file it had when the sort
began".** The drive went away during the sort. Connect it and sort again; it goes on where it stopped.

## Books in the wrong place, or twice

**A folder ends in " (2)".** Either there are two books with the same name or number, or there were and other files are in
the folder or in the one without the " (2)", yours or those of a player, or there was another recording in the folder the
book belongs in. In that last case, **Problems** says "Left … alone: it holds a recording named like this book that
differs from the download". That is an old copy, or one [you
changed](how-it-works.md#if-you-change-files-in-the-library-yourself). Delete the one you do not want.

**"The book's older copy in another format … stays beside the new".** The book was downloaded in another format than
before. The organizer never deletes a book, so both are there. Delete the older one if you do not want both.

**A file was left where it was.** The organizer only moves files it can prove are the book's. **Problems** names the file.
If it is an old copy, delete it.

**A book is under the wrong author or series.** The organizer goes by your export. Correct the book in OpenAudible if you
can, export again and sort. The book then moves.

**You changed the layout and want the old one back.** Choose the old one and sort again. Books are moved, not copied.

**Books are gone from the export but still in the library.** That is meant to be: a sort never deletes books. Delete them
yourself if you want.

**The sorted books belong to "root", or you cannot rename them.** In Docker, set `PUID` and `PGID` to your own ids. Books
that were sorted before need one `sudo chown -R` on the library. See the [Docker guide](docker.md).

## Automatic sorting

**You turned it on and nothing happened.** That is right: choosing it does not start a sort. It waits for the time, or for
the next new book. Press **Start sorting** to sort now.

**A new book was not sorted.** Check these on the Automation page and in your library:

1. Is the book in the export? Export again, over the same file.
2. Has it been two minutes since the last change in the source folder?
3. Does the page say **Automatic sorting can't run**, or **Can't look for new books**? It then says why.
4. Was the organizer running? The desktop app sorts after you close the window only with **Keep running in the
   background**.

**It sorts at the wrong hour.** Times go by the server's clock. In Docker, set `TZ`, such as `TZ: Europe/London`.
If the name is mistyped, times are in UTC, and the log and the page say so.

**No message reaches Slack or Discord.** By default, a message is sent only when something changed or failed. Set
`WEBHOOK_ON` to `always` to try it. The log says "Could not tell the webhook at …" when sending failed.

The [automation guide](automation.md) has all the rules.

## Settings and updates

**A setting is ignored.** The page and the log name each environment variable that could not be understood, and what it
takes. The desktop app does not read them at all.

**Your choices are gone after a restart.** A server started by hand needs `--data <folder>` to keep them. In Docker, `/data`
has to be a folder on your computer.

**"The saved settings could not be read, so the app started with the default settings."** The file was damaged. It is kept
beside the new one, under the name in the message, so you can look up your choices in it. If the message says that the app
will not save over the file, the organizer may not open it: give its account access, then restart it.

**You updated the container and nothing changed.** `docker compose restart` does not fetch a new version. Run
`docker compose pull && docker compose up -d`. If you wrote an exact version in the compose file, change it there.

**The page still looks like version 3 after the update,** without Preview, Automation and History. Reload it: your browser
may have kept the old page.

## Where the log is

| What you have | Where |
| --- | --- |
| Docker | `docker logs openaudible-bookorganizer` |
| Linux, from the `.deb` or `.rpm` | `journalctl -u book-organizer` |
| Linux, installed with the script | `journalctl --user -u book-organizer` |
| Windows service | Event Viewer, under **Windows Logs > Application**. Only warnings and errors are there. |
| macOS, in the background | It keeps no log. Run it in Terminal to see its messages, as shown below. |
| Started by hand | The terminal it runs in |
| Desktop app | It keeps no log file. **History** and **Problems** have the details of each sort. |

On Linux, some systems keep the log where only an administrator can read it. If `journalctl` says that no journal files
were found or opened, use this instead:

```sh
sudo journalctl _SYSTEMD_USER_UNIT=book-organizer.service + USER_UNIT=book-organizer.service
```

On macOS, stop the background service and run it in Terminal:

```sh
launchctl bootout gui/$(id -u)/com.openaudible.bookorganizer.server
book-organizer serve --data ~/.local/share/book-organizer
```

When you have seen enough, press Ctrl+C and start it in the background again:

```sh
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist
```

For most questions, **Problems** on the Sort and History pages says more than the log.

A log holds the paths of your folders and can hold titles of books. Look through it before you post it.

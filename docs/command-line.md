# Command line

`book-organizer` sorts your books, or shows what a sort would do, without the web page. It comes with the
[server edition](install.md#server-edition) and the [Docker image](docker.md). The desktop app does not have it.

You may not need it to sort on a schedule. The **Automation** page does that by itself, as long as the server or the
container is running. The command line is for a computer where nothing should stay running, and for your own scripts.

- [Start here](#start-here)
- [Commands](#commands): [sort](#sort), [preview](#preview), [serve](#serve), [health](#health), [update](#update),
  [version and help](#version-and-help)
- [Where each choice comes from](#where-each-choice-comes-from)
- [Exit codes](#exit-codes)
- [JSON output](#json-output)
- [Run it on a schedule](#run-it-on-a-schedule): [cron](#cron), [systemd timer](#systemd-timer),
  [Windows Task Scheduler](#windows-task-scheduler), [Docker](#docker)

## Start here

See what a sort would do. This changes nothing:

```sh
book-organizer preview --csv books.csv --source OpenAudible/books --destination Library
```

```text
  New       A Study in Scarlet — Arthur Conan Doyle
            Arthur Conan Doyle/Sherlock Holmes/Book 1 (2 MB)
  New       The Sign of the Four — Arthur Conan Doyle
            Arthur Conan Doyle/Sherlock Holmes/Book 2 (2 MB)
  New       The Time Machine — H. G. Wells
            H. G. Wells/The Time Machine (2 MB)

Preview of 4 books: 6 MB to copy. Nothing has been changed.

  New             3
  Updated         0
  Moved           0
  Up to date      0
  Not found       1
  Failed          0

1 book has no audio in the source folder, usually because it is not downloaded yet.
Add --verbose to see which.
No sort has used this destination yet. To start a library there, sort with --new-library.
```

Then sort. The first time, add `--new-library`:

```sh
book-organizer sort --csv books.csv --source OpenAudible/books --destination Library --new-library
```

After that, leave `--new-library` out. A sort then refuses a destination that does not exist or has no record of an earlier
sort. That is what an unplugged drive looks like, and sorting would fill the disk under it.

If you already chose your folders on the web page, point to its settings instead of naming the folders:

```sh
book-organizer sort --data ~/.local/share/book-organizer
```

[Where the settings are](install.md#where-your-settings-are) depends on how you installed it. Two of those folders are
closed to other users:

| Settings of | How to use them |
| --- | --- |
| The Linux package | `sudo -u book-organizer book-organizer sort --data /var/lib/book-organizer`. If the service runs as you, leave out `sudo -u book-organizer`. |
| The Windows service | `book-organizer sort --data "C:\ProgramData\Book Organizer"`, in a command prompt opened as administrator. |
| Docker | `docker exec openaudible-bookorganizer book-organizer sort`. The settings are found without `--data`. |

## Commands

```text
book-organizer <command> [options]
```

Write an option as `--source Books` or `--source=Books`. Put quotes around a path with spaces. A `~` at the start
of a path is your home folder. Without a command, it does the same as `serve`.

### sort

Sorts the library once.

| Option | What it does |
| --- | --- |
| `--csv <file>`, `--export <file>` | The export from OpenAudible, as CSV or JSON. Both names mean the same. |
| `--source <folder>` | The folder OpenAudible keeps the books in. It is only read. |
| `--destination <folder>` | The folder to sort the books into. |
| `--new-library` | Allows a folder that no sort has used before, and creates it if needed. In Docker, the folder must exist. |
| `--layout <layout>` | How folders are named: `bookNumber`, `bookNumberTitle`, `seriesTitle` or `authorTitle`. |
| `--check <check>` | How to see that a sorted book is out of date. `quick` compares its size and a few samples, `full` every byte. |
| `--speed <speed>` | `normal`, or `gentle` to copy one book at a time, for a network or USB drive. |
| `--covers`, `--no-covers` | Copies each book's cover beside it, or does not. |
| `--details`, `--no-details` | Writes each book's details beside it, in an `.opf` file, or does not. |
| `--data <folder>` | Goes by the settings saved in this folder. They are only read. |
| `--verbose` | Lists each book that changes or fails, and each one that was not found. |
| `--quiet` | Prints nothing unless something is wrong. Not together with `--verbose`. |
| `--json` | Prints the result as [JSON](#json-output). |

Options hold for this sort only. If you sort once with another `--layout`, the next sort without it moves the books back.
To keep a layout, choose it on the web page, or use the same option every time.

A sort started here is not added to the **History** page and sends no webhook message.

Ctrl+C stops a sort. Books that were sorted stay sorted, and the next sort goes on from there.

### preview

Shows what a sort would do, and changes nothing. It takes the same options as `sort`, except `--new-library`. The
destination does not have to exist yet.

It lists the first 20 changes. `--verbose` lists them all, and `--quiet` prints only the counts.

To see which books another layout would move:

```sh
book-organizer preview --data ~/.local/share/book-organizer --layout authorTitle --verbose
```

### serve

Runs the web page, and sorts on the schedule chosen there. This is what the background service and the container run.

| Option | What it does |
| --- | --- |
| `--data <folder>` | Keeps the settings and the history in this folder. Without it, they are forgotten when the program stops. |
| `--port <number>` | Port of the web page, instead of 5123. |
| `--host <address>` | The address to listen on. `127.0.0.1`, the default, is for this computer only. `0.0.0.0` is for the whole network. |
| `--csv <file>`, `--source <folder>`, `--destination <folder>` | Fix the export and the folders, so that the page only shows them. Give all three. |

Set a password in the variable `OABO_PASSWORD` before you use `--host 0.0.0.0`. The user name is `admin`. See
[Open the page from other devices](install.md#open-the-page-from-other-devices).

`serve` also reads the [environment variables](docker.md#settings) from the Docker guide.

### health

Asks a running server whether it is well. It prints one line and exits with 0 or 1.

| Option | What it does |
| --- | --- |
| `--url <address>` | The server to ask. Without it, `http://127.0.0.1:5123`, or the address in `ASPNETCORE_URLS`. |

### update

Asks GitHub whether there is a newer version, and prints the command that installs it. Nothing is downloaded or
installed.

### version and help

`book-organizer version` prints the version. `book-organizer help` lists the commands, and `book-organizer help sort`
explains one of them.

## Where each choice comes from

You can give the same choice in more than one place. The first place in the row that has it wins.

| Choice | 1 | 2 | 3 | 4 |
| --- | --- | --- | --- | --- |
| Export and folders | Option | Variable: `CSV_PATH`, `SOURCE_PATH`, `DESTINATION_PATH` | Saved on the web page | |
| Layout, check, covers, details | Option | Saved on the web page | Variable: `FOLDER_LAYOUT`, `COMPARISON_MODE`, `COPY_COVERS`, `WRITE_DETAILS` | `bookNumber`, `quick`, no covers, no details |
| Copy speed | Option | Saved on the web page | | `normal` |

What was saved on the web page counts only when the command knows where it is: from `--data`, or from the variable
`OABO_SETTINGS_PATH`, which the Docker image sets.

## Exit codes

| Code | Meaning | Commands |
| --- | --- | --- |
| 0 | Done. A book that is not in the source folder is no failure. | All |
| 1 | It failed. For `sort` and `preview`, also when only some of the books did. | All |
| 2 | The command is wrong, such as an unknown option. | All |
| 3 | A file or folder cannot be used: it is missing, the drive is not connected, or you have no permission to open it. | `sort`, `preview` |
| 4 | Another sort is running for this destination. | `sort` |
| 10 | There is a newer version. | `update` |
| 75 | Another copy is using the same settings. | `serve` |
| 130 | Canceled, such as with Ctrl+C. | `sort`, `preview` |

Errors and warnings go to the error output (stderr), so a script can keep them apart from the result.

## JSON output

With `--json`, `sort` and `preview` print one JSON document on one line. Everything else goes to the error output. This is
the result of a `sort`, spread out here to make it readable:

```json
{
  "command": "sort",
  "version": "4.0.0",
  "startedUtc": "2026-12-24T03:00:01.2114429Z",
  "finishedUtc": "2026-12-24T03:00:09.1695158Z",
  "csvPath": "/home/me/OpenAudible/books.csv",
  "sourcePath": "/home/me/OpenAudible/books",
  "destinationPath": "/srv/audiobooks",
  "folderLayout": "bookNumber",
  "totalBooks": 4,
  "counts": {
    "new": 1, "updated": 0, "moved": 0, "upToDate": 2, "notFound": 1, "failed": 0, "total": 4
  },
  "problemCount": 1,
  "problems": [
    {
      "kind": "notFound",
      "book": "The Lost World — Arthur Conan Doyle",
      "message": "No audio file for this book in the source folder"
    }
  ],
  "warnings": [],
  "isCanceled": false,
  "error": null,
  "errorCode": null,
  "errorField": null
}
```

| Field | What it holds |
| --- | --- |
| `problems` | At most 500. One about the whole library, such as a full disk, comes first and has `isAboutLibrary`; then failed books. `problemCount` is the full number. `kind` is `notFound`, `failed` or `warning`. |
| `error` | Why the whole sort failed, in words, or `null`. |
| `errorCode`, `errorField` | The same for a script, such as `notFound` and `csvPath`. |

`preview` adds these:

| Field | What it holds |
| --- | --- |
| `isNewLibrary` | `true` when no sort has used the destination yet |
| `bytesToCopy` | How much a sort would copy |
| `freeBytes` | How much room there is on the disk with the library, or `null` when the system does not say |
| `items` | Every book, with `title`, `action`, `from`, `to`, `bytes` and `message`. `action` is `new`, `updated`, `moved`, `upToDate`, `notFound` or `failed`. |

You also get the document when a sort fails or is canceled. Only a wrong command (exit code 2) prints none.

## Run it on a schedule

In each example, sort once by hand first, with `--new-library`. Leave that option out of the scheduled job, so that an
unplugged drive stops the sort instead of filling the disk under it. Name the export and folders in full, because a
scheduled job starts in another folder than you do.

Two sorts of the same library never run at once. The second one stops with exit code 4.

A sort reads the export as it is. It does not make a new one, so books you buy later are sorted once they are in an
export.

### cron

Run `crontab -e` and add one line. This sorts every night at 3:00:

```cron
0 3 * * * $HOME/.local/bin/book-organizer sort --data $HOME/.local/share/book-organizer --quiet
```

With the `.deb`, the `.rpm` or the macOS `.pkg`, the program is `/usr/bin/book-organizer` or
`/usr/local/bin/book-organizer`. With `--quiet` there is output only when something is wrong, and many systems mail you
that.

### systemd timer

This also catches up on a sort that was missed while the computer was off. Make two files in `~/.config/systemd/user`.

`sort-audiobooks.service`:

```ini
[Unit]
Description=Sort audiobooks

[Service]
Type=oneshot
ExecStart=%h/.local/bin/book-organizer sort --data %h/.local/share/book-organizer --quiet
```

`sort-audiobooks.timer`:

```ini
[Unit]
Description=Sort audiobooks every night

[Timer]
OnCalendar=*-*-* 03:00:00
Persistent=true

[Install]
WantedBy=timers.target
```

Turn it on, try it once, and see how it went:

```sh
systemctl --user daemon-reload
systemctl --user enable --now sort-audiobooks.timer
systemctl --user start sort-audiobooks.service
journalctl --user -u sort-audiobooks.service
```

If the last command shows no log, see [Where the log is](troubleshooting.md#where-the-log-is), and use the name
`sort-audiobooks.service` there.

It runs while you are signed in. To have it run without that, use `sudo loginctl enable-linger "$USER"`.

### Windows Task Scheduler

In PowerShell, with your own folders:

```powershell
$action = New-ScheduledTaskAction -Execute 'C:\Program Files\Book Organizer Server\book-organizer.exe' `
  -Argument 'sort --csv "D:\OpenAudible\books.csv" --source "D:\OpenAudible\books" --destination "E:\Audiobooks" --quiet'
$trigger = New-ScheduledTaskTrigger -Daily -At 3am
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable
Register-ScheduledTask -TaskName 'Sort audiobooks' -Action $action -Trigger $trigger -Settings $settings
```

It runs while you are signed in. `-StartWhenAvailable` catches up on a time that was missed. In Task Scheduler, **Last Run
Result** shows the [exit code](#exit-codes).

### Docker

The container sorts on its own with [`SORT_SCHEDULE`](docker.md#automatic-sorting). To start a sort from the computer's
own cron instead:

```cron
0 3 * * * docker exec openaudible-bookorganizer book-organizer sort --quiet
```

Your user must be allowed to use Docker. The sort uses the container's folders, settings and user.

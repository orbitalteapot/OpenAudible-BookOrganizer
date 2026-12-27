# Web API

Everything the web page does goes through a small HTTP API, and your own scripts can use it too. For a sort from a script
on the same computer, the [command line](command-line.md) is usually simpler.

The API is part of the server edition and the Docker image. The desktop app uses it internally, on an address that
changes at every start.

- [Basics](#basics): address, password, JSON, errors
- [Sort from a script](#sort-from-a-script)
- [Endpoints](#endpoints)
  - [Health](#health), [Settings](#settings), [Folders](#folders), [Library](#library), [Sorting](#sorting),
    [Preview](#preview), [History](#history), [Schedule](#schedule), [Updates](#updates)
- [Machine-readable description](#machine-readable-description)

## Basics

### Address

The address is that of the web page, `http://127.0.0.1:5123` unless you changed it. All paths start with `/api/`.

An installed server only answers to its own computer until you
[open it to your network](install.md#open-the-page-from-other-devices).

### Password

If `OABO_PASSWORD` is set, send the user name and password with every request (HTTP Basic). The user name is `admin`, or
what `OABO_USERNAME` says. With `curl`, `-u admin` asks for the password:

```sh
curl -u admin http://127.0.0.1:5123/api/settings
```

In a script, keep the password in a file that only you can read, instead of in the command. For example, a file
`organizer.netrc` that holds:

```text
machine 127.0.0.1 login admin password choose-a-long-one
```

```sh
curl --netrc-file organizer.netrc http://127.0.0.1:5123/api/settings
```

Without the password, every request but [`GET /api/health`](#health) gets status 401:

```json
{ "error": "This organizer needs a user name and a password.", "code": null, "field": null }
```

HTTP Basic does not hide the password. Use it on a home network you trust, or put HTTPS in front.

A server that only answers to certain names refuses a request for any other name with status 400. That is a server with
`ALLOWED_HOSTS` set, or one that only listens on its own computer. `GET /api/health` answers to any name.

### JSON

Requests and answers are JSON in UTF-8. Every request that is not a `GET` needs this header, **also when it has no body**:

```text
Content-Type: application/json
```

Without it, the answer is status 415. This keeps other web sites from starting sorts
or looking at folders through your browser. For the same reason, no web site can show the page in a frame.

Times are in UTC, such as `2026-12-24T12:49:37Z`. Later versions may add fields, so ignore those you do not know.

### Errors

A request that is refused gets an error status and says why:

```json
{ "error": "\"25:00\" is not a time of day. Use a 24-hour time such as \"03:00\".", "code": null, "field": "schedule" }
```

`error` is for a person to read. `field` names the setting that is wrong, if there is one. `code` is for a script:

| `code` | Meaning |
| --- | --- |
| `alreadyRunning` | A sort is running already. |
| `notSet` | The export, the source or the destination is not set. |
| `csvNotFound` | The export is not there. |
| `csvInvalid` | The file is not an OpenAudible export, or cannot be read. |
| `notFound` | The source folder, or the folder to list, is not there. |
| `notReadable` | The organizer has no permission to open the export, the source or the destination. |
| `destinationMissing` | The destination folder is not there. |
| `destinationUnmounted` | The destination has lost the file earlier sorts left in it. The drive may not be connected. |
| `destinationInsideSource` | The destination is the source folder, or inside it. |
| `notWritable` | The destination cannot be written. |
| `destinationBusy` | Another program is sorting into the same folder. |
| `invalidComparisonMode` | The update check is not `quick` or `full`. |
| `browseDisabled` | Folders cannot be listed. |
| `interrupted` | The organizer stopped in the middle of the sort. |

| Status | Meaning |
| --- | --- |
| 200 | Done |
| 202 | Started. Ask for the progress to follow it. |
| 400 | Something is wrong with the request or a setting. The answer says what. |
| 401 | The user name or password is missing or wrong. |
| 403 | Not allowed here, or sent by the page of another web site. |
| 404 | There is no such address, or no such cover. |
| 409 | A sort is running already. |
| 413 | The request is too large. |
| 415 | The `Content-Type` header is missing, is not JSON, or names an encoding other than UTF-8. |

An address the API does not have gets status 404 too. If you get HTML, the address does not start with `/api/`.

## Sort from a script

This starts a sort with the saved settings, waits for it, and prints the result. It needs `curl` and `jq`.

```sh
#!/bin/sh
set -eu
server=http://127.0.0.1:5123

curl --fail-with-body --silent --show-error -X POST -H 'Content-Type: application/json' "$server/api/sort/start" > /dev/null

while :; do
    sleep 5
    run=$(curl --fail --silent --show-error "$server/api/sort/progress")
    [ "$(printf '%s' "$run" | jq -r .state)" = running ] || break
done

printf '%s' "$run" | jq '{error, counts}'
```

With a password, add `--netrc-file organizer.netrc` to both `curl` commands.

## Endpoints

The examples come from a library of 46 books, 5 of them not downloaded. Long lists are cut to the first entry. The
examples leave out the password.

### Health

#### `GET /api/health`

Whether the server runs. It never needs the password.

```sh
curl http://127.0.0.1:5123/api/health
```

```json
{ "status": "ok" }
```

### Settings

#### `GET /api/settings`

The settings in force, and whether each path can be found.

```sh
curl http://127.0.0.1:5123/api/settings
```

```json
{
  "csvPath": "/audiobooks/OpenAudible/books.csv",
  "sourcePath": "/audiobooks/OpenAudible/books",
  "destinationPath": "/audiobooks/Library",
  "folderLayout": "bookNumber",
  "comparisonMode": "quick",
  "copySpeed": "normal",
  "booksAtOnce": 2,
  "copyCovers": false,
  "writeDetails": false,
  "schedule": { "mode": "off", "intervalMinutes": 1440, "time": "03:00", "day": "sunday" },
  "checkForUpdates": true,
  "keepRunningInBackground": false,
  "openAtLogin": false,
  "locks": { "paths": false, "schedule": false, "checkForUpdates": false },
  "pathStatus": { "csv": "ok", "source": "ok", "destination": "ok" },
  "pathMessages": { "csv": null, "source": null, "destination": null },
  "serverWarnings": [],
  "canBrowse": true,
  "version": "4.0.0"
}
```

| Field | Values |
| --- | --- |
| `csvPath` | The export, CSV or JSON |
| `folderLayout` | `bookNumber`, `bookNumberTitle`, `seriesTitle` or `authorTitle` (see [Folder layouts](how-it-works.md#folder-layouts)) |
| `comparisonMode` | `quick` or `full`. The page calls `full` **Verify contents**. |
| `copySpeed` | `normal` or `gentle` |
| `booksAtOnce` | How many books `normal` copies at once. It cannot be changed here. |
| `schedule.mode` | `off`, `changes`, `interval`, `daily` or `weekly` |
| `locks` | `true` for what the server's environment sets, which cannot be changed here |
| `pathStatus` | `ok`, `notSet`, `notFound`, `notReadable` when the organizer has no permission to open it, `empty` for a source folder that holds nothing, or `unmounted` for a destination that has lost the file earlier sorts left in it |
| `pathMessages` | What is wrong with a path that the server's environment sets |
| `serverWarnings` | Environment variables that were ignored, and why |
| `keepRunningInBackground`, `openAtLogin` | Only the desktop app uses these. |

#### `PUT /api/settings`

Changes the settings you send, and leaves the others. It answers with all settings, as above. **It never starts a sort.**

```sh
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"folderLayout": "seriesTitle", "copyCovers": true}' \
  http://127.0.0.1:5123/api/settings
```

To sort every day at half past three:

```sh
curl -X PUT -H 'Content-Type: application/json' \
  -d '{"schedule": {"mode": "daily", "time": "03:30"}}' \
  http://127.0.0.1:5123/api/settings
```

An interval is in minutes, 15 or more. An empty path clears it. If one value is refused, nothing is changed. A setting
that the server fixes is refused too:

```json
{
  "error": "Automatic sorting is set by the server's SORT_SCHEDULE setting and cannot be changed here.",
  "code": null,
  "field": "schedule"
}
```

### Folders

#### `POST /api/browse`

Lists a folder on the server, for choosing the paths. It gives names only, never what is in a file. It is a
`POST` although it changes nothing, so that no other web site can have your browser send it.

| Field | Meaning |
| --- | --- |
| `path` | The full path of the folder. Leave it out for the home folder. |
| `files` | `export` also lists `.csv` and `.json` files. |

```sh
curl -X POST -H 'Content-Type: application/json' \
  -d '{"path": "/audiobooks/OpenAudible", "files": "export"}' \
  http://127.0.0.1:5123/api/browse
```

```json
{
  "path": "/audiobooks/OpenAudible",
  "parent": "/audiobooks",
  "entries": [
    { "name": "books", "path": "/audiobooks/OpenAudible/books", "kind": "folder" },
    { "name": "books.csv", "path": "/audiobooks/OpenAudible/books.csv", "kind": "file" }
  ],
  "roots": ["/home/me", "/", "/mnt"],
  "truncated": false
}
```

`truncated` is `true` when the folder holds more than 1,000 entries. A folder that is not there gives status 400 with
`notFound`. When the server's environment sets the paths, as `docker-compose.yml` does, the answer is status 403 with
`browseDisabled`.

### Library

#### `POST /api/books/parse`

Reads the export and returns its books.

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/books/parse
```

```json
{
  "books": [
    {
      "key": "DEMO000001",
      "title": "A Study in Scarlet",
      "author": "Arthur Conan Doyle",
      "narratedBy": "Cyril Thistlewick",
      "purchaseDate": "2026-01-26T00:00:00",
      "duration": "04:38:00",
      "releaseDate": "2025-12-17T00:00:00",
      "aveRating": 0,
      "genre": "Mystery",
      "seriesName": "Sherlock Holmes",
      "seriesSequence": "1",
      "productID": "DEMO000001",
      "asin": "DEMO000001",
      "bookURL": null,
      "summary": null,
      "description": "<p>An army doctor looking for cheap rooms agrees to share them with a man who can read a life story off a muddy boot.</p>",
      "ratingCount": 0,
      "publisher": "Demo Recordings",
      "shortTitle": "A Study in Scarlet",
      "copyright": null,
      "authorURL": null,
      "filename": "A Study in Scarlet",
      "seriesURL": null,
      "abridged": "unabridged",
      "language": "english",
      "pdfurl": null,
      "imageURL": null,
      "region": null,
      "filePaths": "A Study in Scarlet.m4b",
      "ayce": false,
      "readStatus": null,
      "userID": null,
      "audibleAAX": null,
      "image": "A Study in Scarlet.jpg",
      "m4B": "A Study in Scarlet.m4b",
      "mP3": "",
      "pdf": ""
    }
  ],
  "skippedRows": 0,
  "warnings": [],
  "coverToken": "dde55e6cc0f6"
}
```

`description` and `summary` can hold HTML from the export. Do not put them in a web page as they are.
`skippedRows` counts rows that could not be read.

#### `GET /api/books`

The books as they were last read, without reading the export again.

```sh
curl http://127.0.0.1:5123/api/books
```

The answer is `{ "books": [ … ], "coverToken": "dde55e6cc0f6" }`, with books as above. The list is empty when
nothing has been read since the server started.

#### `GET /api/books/files`

Which books are downloaded: `true` or `false` for each book, in the order of the list of books. `v` is the `coverToken` that
came with that list. Without it, the answer is about the list that was read last. This example is cut to the first three.

```sh
curl 'http://127.0.0.1:5123/api/books/files?v=dde55e6cc0f6'
```

```json
{ "inSource": [true, true, true], "count": 46, "coverToken": "dde55e6cc0f6" }
```

`coverToken` is the same as in the list of books it belongs to. When the export has changed since and the server no longer
has that list, the answer is status 404: read the export again.

#### `GET /api/books/cover`

The cover of one book, from the source folder. `index` is the place of the book in the list, from 0. `v` is the
`coverToken` that came with that list.

```sh
curl -o cover.jpg 'http://127.0.0.1:5123/api/books/cover?index=0&v=dde55e6cc0f6'
```

The answer is a JPEG, PNG or WebP picture, or status 404 when the book has none:

```json
{ "error": "There is no cover for this book.", "code": null, "field": null }
```

### Sorting

#### `POST /api/sort/start`

Starts a sort with the saved settings.

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/sort/start
```

The answer is status 202 with the [progress](#get-apisortprogress), or 409 if a sort is running:

```json
{ "error": "A sort is already running.", "code": "alreadyRunning", "field": null }
```

The body is optional:

| Field | Meaning |
| --- | --- |
| `comparisonMode` | `quick` or `full`, for this sort only |
| `createDestination` | `true` creates a destination folder that is not there. Without it, or when the server's environment sets the paths, the answer is `destinationMissing`. |
| `confirmUnmounted` | `true` sorts into a folder that has lost the file earlier sorts left in it. Without it, the answer is `destinationUnmounted`. |

Do not send the last two from a script that runs on its own. They are the questions that protect you when a drive is not
connected.

#### `GET /api/sort/progress`

The sort that is running, or the last one, however it was started.

```sh
curl http://127.0.0.1:5123/api/sort/progress
```

```json
{
  "state": "finished",
  "trigger": "manual",
  "startedUtc": "2026-12-24T12:49:37.9945268Z",
  "finishedUtc": "2026-12-24T12:49:38.2578461Z",
  "totalBooks": 46,
  "currentBook": 46,
  "percentage": 100,
  "currentTitle": null,
  "counts": {
    "new": 41,
    "updated": 0,
    "moved": 0,
    "upToDate": 0,
    "notFound": 5,
    "failed": 0,
    "total": 46
  },
  "problems": [
    {
      "kind": "notFound",
      "book": "The Case-Book of Sherlock Holmes — Arthur Conan Doyle",
      "message": "No audio file for this book in the source folder"
    }
  ],
  "problemCount": 5,
  "isCanceled": false,
  "preparing": false,
  "error": null,
  "errorCode": null,
  "errorField": null
}
```

| Field | Values |
| --- | --- |
| `state` | `idle` (none since the server started), `running` or `finished` |
| `trigger` | `manual` or `scheduled` |
| `preparing` | `true` while the export is read and the folders are looked through, before the first book |
| `counts` | What happened to each book (see [What a sort does](how-it-works.md#what-a-sort-does-with-each-book)) |
| `problems` | `kind` is `notFound`, `failed` or `warning`. While a sort runs, these are the latest 20; afterwards, at most 500: what is about the whole library first, then failed books, then warnings, then books not found. |
| `problemCount` | How many there are in all |
| `isAboutLibrary` | Only on a problem in `problems`, and only when it is `true`: it is about the whole library, such as a full disk |
| `error` | Why the whole sort failed, or `null`. `errorCode` and `errorField` are as in [Errors](#errors). |

Once a second is often enough to ask.

#### `POST /api/sort/cancel`

Stops the running sort. What it has copied stays.

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/sort/cancel
```

```json
{ "message": "Sort cancellation requested" }
```

When none is running, the answer is status 400 with "No sort is currently running".

### Preview

A preview works out what a sort would do now, and changes nothing. Starting a sort stops a running preview.

#### `POST /api/sort/preview`

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/sort/preview
```

The answer is status 202 with the preview as it is so far, or 409 if a sort is running.

#### `GET /api/sort/preview`

The preview that is running, or the last one. `items` and `problems` come when it is finished.

```sh
curl http://127.0.0.1:5123/api/sort/preview
```

```json
{
  "state": "finished",
  "startedUtc": "2026-12-24T12:49:34.8338335Z",
  "finishedUtc": "2026-12-24T12:49:35.0171544Z",
  "currentBook": 46,
  "totalBooks": 46,
  "percentage": 100,
  "preparing": false,
  "isCanceled": false,
  "error": null,
  "errorCode": null,
  "errorField": null,
  "counts": {
    "new": 41,
    "updated": 0,
    "moved": 0,
    "upToDate": 0,
    "notFound": 5,
    "failed": 0,
    "total": 46
  },
  "bytesToCopy": 9823347,
  "freeBytes": 52428800000,
  "items": [
    {
      "title": "A Study in Scarlet — Arthur Conan Doyle",
      "action": "new",
      "from": null,
      "to": "Arthur Conan Doyle/Sherlock Holmes/Book 1",
      "bytes": 133440,
      "message": null
    }
  ],
  "problems": [
    {
      "kind": "notFound",
      "book": "The Case-Book of Sherlock Holmes — Arthur Conan Doyle",
      "message": "No audio file for this book in the source folder"
    }
  ],
  "problemCount": 5,
  "isStale": false
}
```

`freeBytes` is how much room there is on the disk with the library, or `null` when the system does not say.

A problem about the whole library, such as a full disk, also has `"isAboutLibrary": true`.

`action` is `new`, `updated`, `moved`, `upToDate`, `notFound` or `failed`. `from` and `to` are folders inside the
destination. `isStale` is `true` when the settings have changed or a sort has run since, so the preview may no longer be
right.

#### `POST /api/sort/preview/cancel`

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/sort/preview/cancel
```

```json
{ "message": "Preview cancellation requested" }
```

When none is running, the answer is status 400 with "No preview is currently running".

### History

#### `GET /api/history`

The last 100 sorts of this server, newest first, with up to 100 problems each. Sorts from the command line are not in it.

```sh
curl http://127.0.0.1:5123/api/history
```

```json
{
  "runs": [
    {
      "id": "df7c1b1687994ae89e48f5f758e6330a",
      "startedUtc": "2026-12-24T12:49:42.1687359Z",
      "finishedUtc": "2026-12-24T12:49:42.2073507Z",
      "trigger": "manual",
      "totalBooks": 46,
      "counts": {
        "new": 0,
        "updated": 0,
        "moved": 0,
        "upToDate": 41,
        "notFound": 5,
        "failed": 0,
        "total": 46
      },
      "problemCount": 5,
      "problems": [
        {
          "kind": "notFound",
          "book": "The Case-Book of Sherlock Holmes — Arthur Conan Doyle",
          "message": "No audio file for this book in the source folder"
        }
      ],
      "isCanceled": false,
      "error": null,
      "errorCode": null,
      "repeats": 0
    }
  ]
}
```

`repeats` is how many more times in a row the schedule tried this and failed the same way.

#### `DELETE /api/history`

Clears the history. It touches no book.

```sh
curl -X DELETE -H 'Content-Type: application/json' http://127.0.0.1:5123/api/history
```

```json
{ "runs": [] }
```

### Schedule

#### `GET /api/schedule`

When books are sorted automatically, and where that stands. Change it with [`PUT /api/settings`](#put-apisettings).

```sh
curl http://127.0.0.1:5123/api/schedule
```

```json
{
  "mode": "daily",
  "intervalMinutes": 1440,
  "time": "03:30",
  "day": "sunday",
  "locked": false,
  "nextRunUtc": "2026-12-25T03:30:00Z",
  "lastRun": null,
  "retrying": false,
  "blockedReason": null,
  "timeZone": "Etc/UTC",
  "watch": null
}
```

| Field | Meaning |
| --- | --- |
| `time`, `timeZone` | `time` is on the server's clock, in this time zone. |
| `nextRunUtc` | When the next sort is due, or `null` when that is not known |
| `lastRun` | The last automatic sort: `startedUtc`, `finishedUtc`, `trigger`, `counts`, `problemCount`, `isCanceled`, `error`, `errorCode` |
| `retrying` | `true` when the last one failed, and `nextRunUtc` is the next try |
| `blockedReason` | Why an automatic sort could not start right now, or `null` |

When the mode is `changes`, `watch` says what the organizer sees:

```json
{
  "state": "waiting",
  "lastCheckedUtc": "2026-12-24T12:49:45.3330342Z",
  "changeSeenUtc": null,
  "message": null
}
```

`state` is `waiting` for new books, `settling` while it gives them two minutes to finish, or `unavailable` when the
export or the source folder cannot be read. `message` says why.

### Updates

#### `GET /api/update`

This version, and the newest release that was found. It does not look for a new one itself.

```sh
curl http://127.0.0.1:5123/api/update
```

```json
{
  "currentVersion": "4.0.0",
  "latestVersion": null,
  "updateAvailable": false,
  "releaseUrl": null,
  "notes": null,
  "publishedUtc": null,
  "checkedUtc": null,
  "enabled": true,
  "edition": "server",
  "howTo": "curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh",
  "error": null
}
```

`latestVersion` is `null` until the first look, about a minute after the server starts. `enabled` is `false` when looking
for new versions is turned off. `edition` is `server`, `docker`, `desktop` or `dev`. `howTo` is the command that updates
this copy.

#### `POST /api/update/check`

Asks GitHub for the newest release now, at most once a minute. It installs nothing. The answer is as above, and `error` says
why if it could not find out.

```sh
curl -X POST -H 'Content-Type: application/json' http://127.0.0.1:5123/api/update/check
```

## Machine-readable description

`GET /api/openapi.json` describes the API in the OpenAPI format, version 3.1, for tools that read that
format.

```sh
curl -o openapi.json http://127.0.0.1:5123/api/openapi.json
```

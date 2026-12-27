# Automatic sorting

The organizer can sort on its own: when new books arrive, every few hours, every day or every week. This guide says
exactly when a sort starts, and what happens when one is missed or fails. It is the same for the desktop app, the server
and Docker, except where it says otherwise.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/automation-dark.png">
  <img src="images/automation-light.png" alt="The Automation page asks when books should be sorted. When new books arrive is chosen, and under it: Waiting for new books. Checked just now. Then the result of the last automatic sort.">
</picture>

- [Choose when to sort](#choose-when-to-sort)
- [When new books arrive](#when-new-books-arrive)
- [On a schedule](#on-a-schedule)
- [Missed sorts](#missed-sorts)
- [When a sort fails](#when-a-sort-fails)
- [Unplugged drives and missing shares](#unplugged-drives-and-missing-shares)
- [Fix the schedule with SORT_SCHEDULE](#fix-the-schedule-with-sort_schedule)
- [Messages to Slack, Discord or another service](#messages-to-slack-discord-or-another-service)

## Choose when to sort

First set the export and the two folders on the **Sort** page, and do one sort by hand. Then open the **Automation** page.

| Choice | A sort starts |
| --- | --- |
| **Only when I press Start** | Never by itself. This is how it starts out. |
| **When new books arrive** | When the export has other books or names than before, or there is a new or changed book in the source folder, and nothing has changed for two minutes since. |
| **On a schedule** | Every few hours, every day or every week. |

**Choosing never starts a sort.** Not turning it on, not changing the time, not restarting the organizer with the same
setting. Each change makes the organizer wait for the next time the condition is met. To sort now, press **Start
sorting** on the Sort page.

You can only turn automatic sorting on while the folders work. If one is missing or cannot be written, the page says
which, and the choice is not saved. A destination that is still to be made needs one sort first: press **Start sorting**,
then turn automatic sorting on.

An automatic sort uses the same folders and options as **Start sorting**: the folder layout, the update check, the copy
speed, covers and details files.

### The organizer has to be running

- **Desktop app:** it sorts while it is open. To have it carry on after you close the window, turn on **Keep running in
  the background** on the Automation page. **Start when I sign in** starts it hidden in the tray.
- **Server and Docker:** sorts run on the server, so you can close the web page. The server has to keep running: as a
  [background service](install.md#server-edition), or as a [container](docker.md).

## When new books arrive

The organizer looks at the export and at the source folder once a minute, and compares what it finds with the last time.
For books it compares names, sizes and dates, and does not read them.

**What counts as a change**

- The books in the export are different. Saving the same list again starts nothing, nor do new ratings or, unless details
  are saved beside the books, new descriptions.
- There is a new or changed audio file (`.m4b`, `.mp3` or `.m4a`) or PDF in the source folder, or in a folder the export
  names.
- There is a new or changed cover picture, when **Copy cover pictures** is on.

**What does not**

- Files that were already there when you made this choice.
- A file you delete from the source folder, also while the organizer is closed.
- A folder that was away for a while, such as an unplugged drive, and comes back as it was.
- Choosing another export or source folder on the Sort page. Press **Start sorting** after that.

**How long it waits.** OpenAudible downloads and converts one book after another, so the organizer waits until nothing
has changed for two minutes. If a new file is still empty, it waits for that file, for an hour at most. The page then
says which file it is waiting for.

**Remember the export.** A book that is not in the export is not sorted, even when its file has arrived. Export again
after buying books, over the same file.

**On slow network shares** it looks less often, so that no more than a small part of the time goes into looking.
New books can then take ten minutes or more to be noticed.

## On a schedule

| Choice | When | Good to know |
| --- | --- | --- |
| **Every few hours** | From every 15 minutes up, such as every 6 or 12 hours | Counted from when the last successful sort started, also one you started yourself. If a sort takes longer than the interval, the next one comes one interval after it ends. If that time has already passed when you choose this, or nothing was sorted yet, it is counted from when you choose it. |
| **Every day** | At the time you set | A sort by hand does not change the time of the next one. |
| **Every week** | On the day and at the time you set | The same. |

Times go by the clock of the computer the organizer runs on, and the page shows the next one. In Docker, set `TZ` to your
time zone, such as `TZ: Europe/London`. Without it, a container uses UTC.
Changing the time zone does not start a sort: the next one comes at that time in the new zone.

**When the clocks change,** a time that is skipped that night runs right after the gap. A time that comes twice runs
once.

## Missed sorts

If the computer was asleep or the organizer was not running at the time of a sort, the sort runs once when it is back.
However many were missed, there is only one. Waking from sleep is noticed within five minutes.

With **When new books arrive**, books that arrived meanwhile are found at the next start, and sorted after the usual two
minutes.

If a sort is already running when the next one is due, that sort counts for both.

## When a sort fails

A sort has failed when it could not be done at all, for example because the destination folder is missing. It is tried
again after 15 minutes, or at its next regular time if that is sooner. The Automation page says when, and why. A
successful sort by hand ends the retrying.

A few things are not a failure of this kind:

- **Some books could not be copied.** The rest are sorted, and these are named under **Problems**. They are tried again
  at the next regular time. With **When new books arrive** there is no such time, so they are tried again after 15
  minutes, then after an hour, after six hours, and once a day from then on. A new book, or a sort by hand, starts that
  over.
- **Books not found.** They are in your export but not downloaded.
- **You canceled it.** The books already copied stay. The sort waits for its next regular time or the next new book,
  and is not started again before that. Books that arrived while it was running are sorted then too.

If the organizer is closed in the middle of an automatic sort, that sort is tried again after the next start. It
continues where it stopped: books already copied are left alone. A sort that was cut off by a crash or a power cut is in
the History too.

The **History** page lists the last 100 sorts. A schedule that fails the same way many times in a row is listed once,
with the number of tries.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/history-dark.png">
  <img src="images/history-light.png" alt="The History page: each sort with its date, whether it was started by hand or automatic, how long it took, and what it did.">
</picture>

## Unplugged drives and missing shares

An automatic sort never creates the destination folder. It also looks for the `.openaudible-organizer` file that earlier
sorts left there. An empty folder without it is what an unplugged drive often leaves behind, and sorting into that would
copy your whole library to the wrong disk.

So when the folder or the file is missing, automatic sorts wait, and look again every 15 minutes. The page says what is
wrong. Once the drive is back, they go on by themselves.

If you emptied the folder on purpose, press **Start sorting** and confirm.

When the source folder is missing, does not answer for five minutes, or suddenly holds nothing at all, **When new books
arrive** waits too, and the page says so. If the folder was already empty when you made that choice, the organizer cannot
tell a new folder from an unplugged drive: every book that appears in it then counts as new.

An automatic sort **on a schedule** that finds the source folder missing or empty has failed, and is tried again after 15
minutes.

## Fix the schedule with SORT_SCHEDULE

On a server or in Docker, you can set the schedule outside the page. The page then shows it but cannot change it. The
desktop app ignores this setting.

| `SORT_SCHEDULE` | A sort starts |
| --- | --- |
| `off` | Never by itself |
| `changes` | When new books arrive |
| `30m`, `6h`, `1d` | Every 30 minutes, 6 hours or 1 day. At least `15m`. A number alone means hours. |
| `daily 03:00` | Every day at 3 in the morning |
| `weekly sunday 03:00` | Every Sunday at 3 in the morning. `sun` works too. |

Times are on a 24-hour clock. Upper and lower case are the same. Leave it out, or empty, to choose on the page.

For Docker, put it in `docker-compose.yml`, then run `docker compose up -d`:

```yaml
    environment:
      TZ: Europe/London
      SORT_SCHEDULE: daily 03:00
```

For a background service without Docker, the install guide says
[where to set it on each system](install.md#other-settings-of-the-background-service).

Starting the organizer with a new `SORT_SCHEDULE` does not start a sort either: it waits for the first time. A restart
with the same value changes nothing.

If the value cannot be read, it is ignored, and both the log and the page say so.

**`SORT_INTERVAL` still works.** This is the setting from version 3. It only takes intervals, such as `6h` or `1d`. If
you set both, `SORT_SCHEDULE` is used.

### Use your own scheduler

You can also leave automatic sorting off and call `book-organizer sort` from cron, Task Scheduler or a script. The
[command-line guide](command-line.md) lists its options and exit codes. Sorts started that way are not in the History,
and send no message.

## Messages to Slack, Discord or another service

A server or container can tell another service when a sort is finished. Set these two where you set `SORT_SCHEDULE`:

| Setting | What it does |
| --- | --- |
| `WEBHOOK_URL` | The address to send to. It starts with `https://` or `http://`. |
| `WEBHOOK_ON` | Which sorts to tell about. `changes` is used when you leave it out. |

| `WEBHOOK_ON` | You get a message when |
| --- | --- |
| `changes` | A book was new, updated or moved, or something failed |
| `problems` | The sort failed, or had a problem other than books that are not downloaded |
| `always` | Any sort is finished |

Slack and Discord webhook addresses are written to work as they are: Slack shows `text`, and Discord shows `content`,
which hold the same sentence.

This is what is sent, as a `POST` with JSON:

```json
{
  "event": "sort.finished",
  "trigger": "manual",
  "startedUtc": "2026-12-24T12:52:13.6971466Z",
  "finishedUtc": "2026-12-24T12:52:14.3718846Z",
  "counts": {
    "new": 41,
    "updated": 0,
    "moved": 0,
    "upToDate": 0,
    "notFound": 5,
    "failed": 0,
    "total": 46
  },
  "problemCount": 5,
  "isCanceled": false,
  "error": null,
  "text": "Manual sort finished: 41 new, 5 not found (5 problems).",
  "content": "Manual sort finished: 41 new, 5 not found (5 problems)."
}
```

`trigger` is `manual` or `scheduled`. `error` says why a sort failed. The books themselves are not named. An error message
can hold the path of a folder.

- A schedule that keeps failing the same way sends one message, not one every 15 minutes.
- The other service has 10 seconds to answer. If it does not, or has a fault of its own, it is tried once more after 5
  seconds. After that the message is dropped, and the log says so.
- A slow or broken service never holds up a sort.
- Treat the address like a password: whoever has it can usually post to your channel. The log only shows the name of the
  server it goes to.

For anything more, such as which books were new, ask the [web API](api.md).

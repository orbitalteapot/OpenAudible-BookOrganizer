# Docker

The Docker edition is the web page of the server edition, in a container. It does the same work as a
[direct install](install.md), so choose whichever suits the computer you have.

The image is `ghcr.io/orbitalteapot/openaudible-bookorganizer`, for Intel and AMD (amd64) and ARM (arm64) computers. There
is no hyphen between "book" and "organizer".

- [Set it up with the script](#set-it-up-with-the-script)
- [Set it up with Compose](#set-it-up-with-compose)
- [Settings](#settings)
- [Who the sorted books belong to](#who-the-sorted-books-belong-to)
- [Folders and volumes](#folders-and-volumes)
- [USB disks and network shares](#usb-disks-and-network-shares)
- [Who can open the page](#who-can-open-the-page)
- [Check that it runs](#check-that-it-runs)
- [Update](#update)
- [Upgrade from 3.x](#upgrade-from-3x)
- [Remove](#remove)

## Set it up with the script

On macOS or Linux, with Docker and Docker Compose installed:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --docker
```

It asks for the folder OpenAudible keeps your books in, for your library folder, and for the export. The library folder
must already exist. The script then works out which user the books should belong to and your time zone, writes
`docker-compose.yml` in `~/book-organizer`, and starts the container. The page opens at <http://localhost:5123>, at first
only on that computer.

If Docker needs root on your computer, end the command with `| sudo sh -s -- --docker` instead.

To install without questions, give the answers as options:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --docker --yes \
  --source /home/me/OpenAudible/books --destination /srv/audiobooks --export /home/me/OpenAudible/books.csv
```

| Option | What it does |
| --- | --- |
| `--source <folder>` | The folder OpenAudible keeps your books in. |
| `--destination <folder>` | The library to sort into. It must exist. |
| `--export <file>` | The export. Without it, put the export in `~/book-organizer/data` as `books.csv`. |
| `--dir <folder>` | Where `docker-compose.yml` goes, instead of `~/book-organizer`. |
| `--port <number>` | Port of the web page, instead of 5123. |
| `--lan` | Lets your network open the page, with a password. |
| `--puid <number>`, `--pgid <number>` | The user and group the books should belong to. |
| `--version <version>` | That version instead of the latest. |
| `--no-start` | Writes the files, but does not start the container. |

## Set it up with Compose

1. Make a folder for it, with a folder `data` inside.
2. Export your books from OpenAudible and save the file as `data/books.csv`.
3. Save this as `docker-compose.yml` beside `data`, and change the three `/path/to/...` folders. `books` and
   `art` are both in OpenAudible's own folder:

   ```yaml
   services:
     # The name it had in version 3. Under another one, the old container would stay and keep the port.
     book-organizer-web:
       image: ghcr.io/orbitalteapot/openaudible-bookorganizer:latest
       container_name: openaudible-bookorganizer
       restart: unless-stopped
       ports:
         - "127.0.0.1:5123:5123"
       environment:
         PUID: 1000
         PGID: 1000
         CSV_PATH: /data/books.csv
         SOURCE_PATH: /source
         DESTINATION_PATH: /destination
       volumes:
         - ./data:/data
         - /path/to/OpenAudible/books:/source:ro
         - type: bind
           source: /path/to/OpenAudible/art
           target: /art
           read_only: true
           bind:
             create_host_path: false
         - type: bind
           source: /path/to/your/library
           target: /destination
           bind:
             create_host_path: false
   ```

4. Set `PUID` and `PGID` to your own numbers, which the command `id` shows.
5. Run `docker compose up -d` and open <http://localhost:5123>.

The Sort page shows the three folders and whether each was found. Press **Preview** to see what a sort would do, and
**Start sorting** to do it.

With `127.0.0.1` in `ports`, only this computer can open the page. To open it from other devices, see
[Who can open the page](#who-can-open-the-page).

The [docker-compose.yml](../docker-compose.yml) in this repository is a longer version with every option explained. It
publishes the port to your whole network, so set a password if you use it as it is.

After any change to the file, run `docker compose up -d` again.

## Settings

All settings are environment variables. The first three are the only ones you need.

| Variable | Default | What it does |
| --- | --- | --- |
| `CSV_PATH` | None | The export, as a path inside the container. |
| `SOURCE_PATH` | None | The folder with your books, inside the container. |
| `DESTINATION_PATH` | None | The library to sort into, inside the container. Setting any of these three fixes all three: the page shows them but cannot change them. |
| `PUID` | None (root) | Number of the user the books should belong to. Docker only. |
| `PGID` | Same as `PUID` | Number of the group. Needs `PUID`. Docker only. |
| `UMASK` | `022` | Permissions of new files, in octal. `"002"` lets your group change the books. Docker only. |
| `TZ` | UTC | Time zone for `daily` and `weekly`, such as `America/New_York`. Docker only: a direct install uses the computer's time zone. |
| `SORT_SCHEDULE` | Chosen on the page | When to sort automatically. See [below](#automatic-sorting). |
| `SORT_INTERVAL` | None | The older way to say how often, such as `6h`. It still works. `SORT_SCHEDULE` wins over it. |
| `FOLDER_LAYOUT` | `bookNumber` | `bookNumber`, `bookNumberTitle`, `seriesTitle` or `authorTitle`. * |
| `COPY_COVERS` | `false` | Puts the cover picture beside each book. Needs the [folder with the pictures](#folders-and-volumes). * |
| `WRITE_DETAILS` | `false` | Writes an `.opf` file with author, narrator, series and more beside each book. * |
| `COMPARISON_MODE` | `quick` | How to see that a sorted book is out of date. `quick` compares size and samples, `full` reads every byte. * |
| `OABO_MAX_PARALLELISM` | A quarter of the CPU cores, from 2 to 8 | Books copied at once at the **Normal** copy speed. **Gentle** always copies one. |
| `OABO_PASSWORD` | None | The page asks for this password. |
| `OABO_USERNAME` | `admin` | The name that goes with the password. |
| `ALLOWED_HOSTS` | Any name | The names the page may be opened by, with commas between them, such as `nas.local, books.example.com`. IP addresses and `localhost` always work. |
| `WEBHOOK_URL` | None | Address to send a message to after a sort. See [Automation](automation.md). |
| `WEBHOOK_ON` | `changes` | Which sorts to tell about: `changes`, `problems` or `always`. |
| `CHECK_FOR_UPDATES` | `true` | Looks on GitHub for new versions. When set, the page cannot change it. |
| `OABO_SETTINGS_PATH` | `/data/settings.json` | Where choices made on the page are saved. The history is kept beside it. Map a folder to any other place you choose, or the choices are lost with the container. |
| `ASPNETCORE_URLS` | `http://0.0.0.0:5123` | Address and port inside the container. To use another port, change `ports` instead. |

\* Only a starting point. Once you choose on the page, the saved choice wins.

A value the organizer cannot read is ignored, with a warning in the log and on the page. In `ALLOWED_HOSTS` only the
name it cannot read is left out. Only a wrong `PUID`, `PGID` or
`UMASK` stops the container, with a message in the log.

### Automatic sorting

| `SORT_SCHEDULE` | When it sorts |
| --- | --- |
| `changes` | When new books have arrived |
| `30m`, `6h`, `1d` | That often. The shortest is 15 minutes. |
| `daily 03:00` | Every day at that time |
| `weekly sunday 03:00` | Every week, on that day and time |
| `off` | Never, only when you press **Start sorting** |

This fixes the schedule. Leave it out to choose on the **Automation** page instead. The [automation guide](automation.md)
explains missed sorts and retries.

## Who the sorted books belong to

Without `PUID`, the container works as root. The sorted books then belong to root, and you may not be able to rename or
delete them yourself. Set `PUID` and `PGID` to your own numbers:

```console
$ id
uid=1000(me) gid=1000(me) groups=1000(me)
```

That user must be able to read the books and the export, and write in the library.

When it starts, the container makes this user the owner of `/data` and of the settings and history files. If
`OABO_SETTINGS_PATH` names another folder, it does the same there only when the folder belongs to root and holds nothing
else. Otherwise, let this user write there yourself. It never changes the owner of your export or your library. If books in the library belong to root from an earlier version, change
that once yourself:

```sh
sudo chown -R 1000:1000 /path/to/your/library
```

You can use Docker's own `user: "1000:1000"` instead. `PUID` and `PGID` are then ignored, and you have to make sure that
user can write in `data`.

### Give the container less access

The container works with a read-only file system and three capabilities, which `PUID` and `PGID` need:

```yaml
    read_only: true
    security_opt: ["no-new-privileges:true"]
    cap_drop: [ALL]
    cap_add: [CHOWN, SETUID, SETGID]
```

## Folders and volumes

| In the container | What it is for |
| --- | --- |
| `/data` | Your settings and the history. The example keeps the export here too. |
| `/source` | Your audiobooks. They are only read, and `:ro` makes sure of it. |
| `/art` | OpenAudible's cover pictures. They are only read. |
| `/destination` | The sorted library. |

The names `/source` and `/destination` are only a habit. What counts is that `SOURCE_PATH` and `DESTINATION_PATH` name the
same folders as `volumes` does.

OpenAudible keeps its cover pictures in a folder `art` beside `books`, and the organizer looks for them beside
`SOURCE_PATH`. For `/source`, that is `/art`. Without this folder, the Library shows drawn covers and `COPY_COVERS` finds
nothing to copy. If you have no such folder, leave these lines out, or the container does not start.

The library cannot be the folder with your books, or a folder inside it. In a container the organizer cannot always tell.

The library folder is written the long way, with `create_host_path: false`, for a reason. Written the short way, Docker
creates a folder that does not exist. After a typing mistake, or with a drive unplugged, your library would then be copied
to a place you never look. The organizer does not create a missing library folder in a container either: it says that it
was not found.

## USB disks and network shares

Docker looks for your folders once, when the container starts. A drive that is connected later is a problem: if the
library folder is missing at that moment, the container does not start, and `restart` does not try again.

On Linux, bind the folder the drive is mounted **in**, which is always there. For a share mounted at `/mnt/nas`, that is
`/mnt`. For a USB disk, it is often `/media/<your user name>`.

```yaml
    environment:
      DESTINATION_PATH: /destination/nas/Audiobooks
    volumes:
      - type: bind
        source: /mnt
        target: /destination
        bind:
          propagation: rslave
          create_host_path: false
```

`rslave` passes a drive on to the container when the computer mounts it. Until then, the page says that the library is
missing, and automatic sorts try again every 15 minutes.

This works with Docker Engine on Linux. With Docker Desktop, connect the drive first, then run
`docker restart openaudible-bookorganizer`.

For a slow drive, choose the copy speed **Gentle** on the Sort page. It copies one book at a time.

## Who can open the page

Whoever opens the page can start sorts. This line decides who can:

| `ports` | Who can open it |
| --- | --- |
| `"127.0.0.1:5123:5123"` | Only the computer Docker runs on |
| `"5123:5123"` | Every device on your network |
| `"8080:5123"` | The same, on port 8080 |

Before you open it to your network, set a password. Put it in a file named `.env` beside `docker-compose.yml`:

```sh
OABO_PASSWORD='choose-a-long-one'
```

and add this under `environment`:

```yaml
      OABO_PASSWORD: ${OABO_PASSWORD}
```

Then sign in as `admin`.

Without a password, the web sites that anyone on your network opens can reach the organizer as well, by pointing a name
of their own at it. If you do without one, list the names you open the page by in `ALLOWED_HOSTS`. If a reverse proxy
passes on another name, list that one too.

The password is sent without encryption (HTTP Basic). On a home network you trust, that is a fair choice. Anywhere else,
and always when the page can be reached from the internet, put a reverse proxy with HTTPS in front of it.
Wrong passwords are written to the log, at most once a minute, with the address they came from. Behind a proxy, that is
the proxy's address. The organizer does not limit how often somebody can try, so set a limit in the proxy.

## Check that it runs

```sh
docker ps                                 # says "healthy" after a moment
docker logs openaudible-bookorganizer     # what it found, and a line for each sort
```

The log starts with the version, whether a password is required, and each of the three paths with whether it was found.
Look there first when something is not right.

The container checks its own health once a minute. Your own monitoring can use the same address, which needs no password:

```console
$ curl http://localhost:5123/api/health
{"status":"ok"}
```

The [command line](command-line.md) works in the running container, with its folders, settings and user:

```sh
docker exec openaudible-bookorganizer book-organizer preview
docker exec openaudible-bookorganizer book-organizer sort
```

## Update

```sh
docker compose pull
docker compose up -d
```

Settings, history and books stay as they are. If you used the script, running it again does the same. Whether there is a
new version is shown at the foot of the sidebar on the page. The container never updates itself.

| Tag | What you get |
| --- | --- |
| `latest` | The newest release |
| `4.0` | The newest 4.0 release, so only fixes |
| `4.0.0` | Exactly that version |

## Upgrade from 3.x

Your `docker-compose.yml` for 3.x keeps working, with all its variables, and your settings are read from `/data` as
before. Your library keeps its folder layout, though the first sort
[may move a few books](how-it-works.md#libraries-sorted-by-version-3). These things are different:

- **The image is ready-made.** The old file built it from the source code. Replace the `build:` lines with
  `image: ghcr.io/orbitalteapot/openaudible-bookorganizer:latest`.
- **`PUID` and `PGID` are new.** They decide who the sorted books belong to. If an earlier version ran as root, first
  [change the owner](#who-the-sorted-books-belong-to) of the library.
- **You can set a password.** The old file published the port to your whole network, and nobody was asked for anything.
  [Protect the page](#who-can-open-the-page) if others can reach it.
- **An automatic sort waits for its time.** It no longer runs at once when you set the schedule or first start the
  container.

To take the new example file:

1. Stop version 3: run `docker compose down` in the folder of the old file. If you started it with `docker run` instead
   of Compose, run `docker rm -f openaudible-bookorganizer`. Your books and settings stay.
2. Keep the folder `data`. It has your settings.
3. Put the new [docker-compose.yml](../docker-compose.yml) beside it in place of the old one, and copy your own folders
   and variables into it.
4. Run `docker compose up -d`. Open the page and press **Preview** before you sort. If the page still looks like
   version 3, reload it: your browser may have kept the old one.

If you would rather [use the script](#set-it-up-with-the-script), do step 1 first. It sets up a new folder, with settings of
its own.

## Remove

```sh
docker compose down
```

That removes the container. Your library, your audiobooks and the folder `data` stay. Delete the folder with
`docker-compose.yml` yourself if you no longer need the settings.

If you used the script, it can do this too. Add `--delete-settings` to delete the settings as well:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --uninstall --docker
```

If something does not work, see [Troubleshooting](troubleshooting.md).

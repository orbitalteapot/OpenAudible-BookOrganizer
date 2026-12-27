# Install

This guide covers the **desktop app** and the **server edition**, both installed directly on Windows, macOS or Linux. To
run the organizer in a container instead, see the [Docker guide](docker.md). All of them sort books the same way.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/editions-dark.svg">
  <img src="images/editions-light.svg" width="830" alt="Three editions. Desktop: an app with a window and a tray icon. Server: a web page and a command line. Docker: the same web page, in a container.">
</picture>

Every file is on the [latest release](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest) page.
File names contain the version, written as `<version>` below.

- [Warnings you will see](#warnings-you-will-see)
- [Desktop app](#desktop-app)
- [Server edition](#server-edition): [Windows](#windows), [macOS](#macos), [Linux](#linux),
  [without installing](#without-installing)
- [Choose your folders](#choose-your-folders)
- [Open the page from other devices](#open-the-page-from-other-devices)
- [Other settings of the background service](#other-settings-of-the-background-service)
- [Update](#update)
- [Uninstall](#uninstall)
- [Where your settings are](#where-your-settings-are)

## Warnings you will see

Nothing in this project is code-signed, because signing certificates cost money every year. Your system does not know
who made the files, and says so.

| System | What it shows | What to do |
| --- | --- | --- |
| Windows | "Windows protected your PC" | Choose **More info**, then **Run anyway**. |
| Windows | A question whether to allow changes, from an unknown publisher | Choose **Yes**. |
| Windows 11 | "Smart App Control blocked an app that may be unsafe" | There is no button to run it anyway. See below. |
| macOS | Apple could not check the file for malicious software | Close the message. Open **System Settings > Privacy & Security**, scroll down and choose **Open Anyway**. |
| macOS | The app "is damaged and can't be opened" | macOS can say this about an unsigned app that was downloaded with a browser. Run the command below. |

**Smart App Control** is on in some installations of Windows 11, and off in most. It can only be turned off for the whole
computer, under **Windows Security > App & browser control > Smart App Control settings**, and Windows may not let you
turn it on again. If you would rather keep it, run the organizer on another computer or a NAS, or with
[Docker](docker.md), and use its web page.

For the last one in the table, move the app to Applications, then run this in Terminal. It removes the mark macOS puts on downloaded
files:

```sh
xattr -dr com.apple.quarantine "/Applications/OpenAudible Book Organizer.app"
```

To be sure a download is the file that was released, compare its checksum with the one in `SHA256SUMS.txt` on the same
release page. The [install scripts](#server-edition) do this for you.

| System | Command that prints the checksum |
| --- | --- |
| Windows (PowerShell) | `Get-FileHash <file>` |
| macOS | `shasum -a 256 <file>` |
| Linux | `sha256sum <file>` |

A matching checksum means the download is complete and unchanged. It does not replace a signature.

## Desktop app

An app with a window of its own. This is the one to pick for the computer you use OpenAudible on.

| Your computer | File | How to install it |
| --- | --- | --- |
| Windows | `OpenAudible-Book-Organizer-<version>-windows-x64.exe` | Open it and follow the steps. |
| Mac with Apple silicon | `OpenAudible-Book-Organizer-<version>-macos-arm64.dmg` | Open it and drag the app to Applications. |
| Mac with an Intel processor | `OpenAudible-Book-Organizer-<version>-macos-x64.dmg` | Open it and drag the app to Applications. |
| Debian, Ubuntu | `OpenAudible-Book-Organizer-<version>-linux-amd64.deb` | `sudo apt install ./<file>` |
| Fedora and others with `dnf` | `OpenAudible-Book-Organizer-<version>-linux-x86_64.rpm` | `sudo dnf install ./<file>` |
| Any other Linux | `OpenAudible-Book-Organizer-<version>-linux-x86_64.AppImage` | `chmod +x <file>`, then run it. |

The desktop app needs Windows 10 or newer, or macOS 13 Ventura or newer. On Windows and Linux, it is for 64-bit Intel and
AMD processors.

On openSUSE, use the AppImage: the `.rpm` files ask for packages by names it does not have.

The AppImage does not bring in what it needs from your system, as the `.deb` and `.rpm` do. If it mentions FUSE, install
your distribution's FUSE 2 library. If it opens but says **Book Organizer didn't start**, install the ICU library
(`libicu`).

### Keep sorting after you close the window

By default the app sorts only while it is open. Once you have turned on automatic sorting on the **Automation** page, two
switches appear there:

- **Keep running in the background** keeps the app in the system tray (the menu bar on a Mac) when you close the window.
- **Start when I sign in** starts it hidden there, ready for the next sort.

Some Linux desktops show no tray icons. Open the app again to bring the window back, and use **Quit** in its title bar to
stop it.

## Server edition

The program `book-organizer`: a web page you open in any browser, and a [command line](command-line.md). It can run in the
background on a computer that is always on.

The quickest way to install it is a script. On macOS and Linux, in a terminal:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --server
```

On Windows, in PowerShell:

```powershell
irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1 | iex
```

Both download from this project's releases, check the download, and ask whether to keep the organizer running in the
background. Then open <http://127.0.0.1:5123> on that computer.

To choose an installer yourself, use one of these:

| System | File |
| --- | --- |
| Windows | `book-organizer-<version>-windows-x64-setup.exe` |
| Mac with Apple silicon | `book-organizer-<version>-macos-arm64.pkg` |
| Mac with an Intel processor | `book-organizer-<version>-macos-x64.pkg` |
| Debian, Ubuntu | `book-organizer-<version>-linux-x64.deb` or `-linux-arm64.deb` |
| Fedora and others with `dnf` | `book-organizer-<version>-linux-x64.rpm` or `-linux-arm64.rpm` |

### Windows

The setup offers two choices:

- **"book-organizer" in every command prompt** lets you type the command in any folder. It is on unless you turn it off.
- **Run in the background, starting with Windows** adds a Windows service. It is off unless you turn it on. The
  PowerShell script asks about this one.

With the service, use **Open Book Organizer** in the Start menu. After a restart, it may take a few minutes before the
page answers. Without the service, **Start Book Organizer** runs it for as long as its window stays open. To change your
mind later, run the setup again.

#### Let the service into your folders

The service has an account of its own, which cannot see into your user folder. Open a command prompt as administrator and
run these two lines with your own folders:

```bat
icacls "C:\Users\me\OpenAudible" /grant "NT SERVICE\BookOrganizer:(OI)(CI)RX"
icacls "D:\Audiobooks" /grant "NT SERVICE\BookOrganizer:(OI)(CI)M"
```

The first is the folder OpenAudible keeps your books in. The service may only read there, so keep the export there too.
The second is the library to sort into, where it may also write.

#### A library on a network drive

The service's own account cannot use a network drive, so have it run as you:

1. Let yourself write its settings. In a command prompt opened as administrator:

   ```bat
   icacls "C:\ProgramData\Book Organizer" /grant "%USERNAME%:(OI)(CI)M"
   ```

2. Open **Services**, then **OpenAudible Book Organizer**, then **Log On**. Choose **This account** and enter your own
   account and password.
3. Restart the service.
4. On the Sort page, type the folder as `\\server\share\Audiobooks`. A drive letter such as `Z:` does not exist for a
   service.

### macOS

**With the script**, the program goes in your home folder and nothing needs an administrator. Say yes to the background
question and it starts whenever you sign in. If macOS asks whether `book-organizer` may use a folder or an external drive,
allow it.

**With the `.pkg`**, the program is installed for everyone on the Mac. It does not start by itself. To run it for as long
as the Terminal window is open:

```sh
book-organizer serve --data ~/.local/share/book-organizer
```

To have it start whenever you sign in:

```sh
mkdir -p ~/Library/LaunchAgents
cp /usr/local/lib/book-organizer/com.openaudible.bookorganizer.server.plist ~/Library/LaunchAgents/
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist
```

To restart it, whichever way you installed it:

```sh
launchctl kickstart -k gui/$(id -u)/com.openaudible.bookorganizer.server
```

### Linux

There are two ways. The program needs a distribution with glibc, so on Alpine use [Docker](docker.md). On openSUSE, use
the script: the `.rpm` asks for packages by names it does not have.

**In your home folder, with the script.** This needs no root. The service runs as you, so it can reach whatever you can.
It runs while you are signed in. To have it run without that, and start with the computer:

```sh
sudo loginctl enable-linger "$USER"
```

These commands are useful later:

```sh
systemctl --user restart book-organizer     # after changing its settings file
journalctl --user -u book-organizer         # what it has been doing
```

**For the whole computer, with a package.** Install the `.deb` or `.rpm`:

```sh
sudo apt install ./book-organizer-<version>-linux-x64.deb       # Debian, Ubuntu
sudo dnf install ./book-organizer-<version>-linux-x64.rpm       # Fedora
```

It is not started yet. The service normally has a user of its own, `book-organizer`, which cannot open most home folders.
The simplest way is to run it as yourself; the sorted books then belong to you. Run `sudo systemctl edit book-organizer`
and add, with your own user name and group:

```ini
[Service]
User=me
Group=me
```

Then start it, now and with the computer:

```sh
sudo systemctl enable --now book-organizer
```

The script can do all of this in one go. It shows each command it runs as root:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --server --system --service --run-as "$USER"
```

If you prefer to keep the separate user, let it into your folders instead. The first line is for the folder OpenAudible
uses, the second for the library, and the third lets it pass through your home folder:

```sh
sudo setfacl -R -m u:book-organizer:rX -m d:u:book-organizer:rX /home/me/OpenAudible
sudo setfacl -R -m u:book-organizer:rwX -m d:u:book-organizer:rwX /srv/audiobooks
sudo setfacl -m u:book-organizer:x /home/me
```

**Browse** cannot list your home folder then. Type the path of the folder instead, such as `/home/me/OpenAudible`, and
press Enter. From there you can browse on.

Keep the export in the OpenAudible folder, and not in `/tmp`: the service has a `/tmp` of its own. Its log is in
`journalctl -u book-organizer`.

### Without installing

Every release also has plain archives with the program, the web page and a short README:

| System | File |
| --- | --- |
| Windows | `book-organizer-<version>-win-x64.zip` |
| Mac with Apple silicon | `book-organizer-<version>-osx-arm64.tar.gz` |
| Mac with an Intel processor | `book-organizer-<version>-osx-x64.tar.gz` |
| Linux, Intel and AMD | `book-organizer-<version>-linux-x64.tar.gz` |
| Linux, ARM | `book-organizer-<version>-linux-arm64.tar.gz` |

Unpack it, open a terminal (on Windows, PowerShell) in that folder and run:

```sh
./book-organizer serve --data settings
```

`--data` names the folder your choices and the history are kept in. Without it, they are forgotten when the program
stops. Ctrl+C stops it.

- **macOS:** if it cannot be opened, run `xattr -dr com.apple.quarantine .` once in that folder.
- **Linux:** if it cannot find a valid ICU package, install your distribution's ICU library (`libicu`, or `libicu-dev`
  on Debian and Ubuntu). If the log says that the computer has no time zone data, install `tzdata`.

### Install without questions

For a script of your own. The options of `install.sh` go after `sh -s --`:

| Option | What it does |
| --- | --- |
| `--server --yes` | Installs in the home folder and asks nothing. Without `--service`, no background service is set up. |
| `--service`, `--no-service` | Sets up the background service, or does not. |
| `--port 8080` | Port of the web page, for the background service. Not together with `--system`. |
| `--lan` | Lets your network open the page, [with a password](#open-the-page-from-other-devices). For the background service, and not together with `--system`. |
| `--server --system` | Installs the `.deb`, `.rpm` or `.pkg` for the whole computer. Uses root. |
| `--run-as me` | With `--system` on Linux: the user the service runs as. |
| `--version 4.0.0` | That version instead of the latest. |
| `--help` | Lists every option, also those for Docker. |

In PowerShell, options need this longer form:

```powershell
& ([scriptblock]::Create((irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1))) -Service -Yes
```

They are `-Service`, `-NoService`, `-Version 4.0.0`, `-Yes`, `-Uninstall` and `-DeleteSettings`.

## Choose your folders

Open the **Sort** page and press **Browse** next to each of the three:

| Field | What to choose |
| --- | --- |
| **OpenAudible export** | The book list you exported from OpenAudible, as CSV or JSON. |
| **Source folder** | Where OpenAudible keeps your downloaded books. Files here are only read. |
| **Destination folder** | Where the sorted library goes. It cannot be the source folder or a folder inside it. |

For a destination that does not exist yet, press **New folder** in the server's folder window and name it. The first
sort creates it, after asking you. Do this before you turn automatic sorting on, which needs a folder that is there.

On the server's web page, **Browse** shows the folders of the computer the organizer runs on, not of the device in your
hand.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/sort-dark.png">
  <img src="images/sort-light.png" alt="The Sort page. The export, the source folder and the destination folder each have a Browse button and say Found. Beside them are the four folder layouts, below them the options, and at the bottom the buttons Preview and Start sorting.">
</picture>

Each choice is saved at once. **Preview** then shows what a sort would do, without changing anything.

On a server you can also fix the folders so that the page cannot change them, with the
[options of `serve`](command-line.md#serve) or with [environment variables](docker.md#settings). Most variables in that
table work without Docker too, and it marks the few that do not.
[Other settings of the background service](#other-settings-of-the-background-service) says where to put them.

## Open the page from other devices

The server edition starts out closed: only the computer it runs on can open the page. To use it from a phone or another
computer, let it listen on your network **and set a password**. Whoever opens the page can start sorts and look through
that computer's folders. Without a password, so can the web sites that anyone on your network opens.

The user name is `admin`, unless you set another in `OABO_USERNAME`. In the password, use letters, digits and
`. _ ~ @ % + = : , -`, which mean the same in every file below.

**Installed with the script, on macOS or Linux.** For a first installation, add `--lan` and it makes up a password and
shows it to you:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --server --service --lan
```

If the background service is there already, open `~/.config/book-organizer/server.env`. Change the address, remove the `#`
in front of `OABO_PASSWORD` and choose your own, so that it has these two lines. Then restart the service:

```sh
ASPNETCORE_URLS=http://0.0.0.0:5123
OABO_PASSWORD=choose-a-long-one
```

**Linux package.** The same two lines are in `/etc/book-organizer/server.env`. Remove the `#` in front of them, set your
password, and run `sudo systemctl restart book-organizer`.

**Windows service.** In a command prompt opened as administrator, with your own password:

```bat
reg add HKLM\SYSTEM\CurrentControlSet\Services\BookOrganizer /v Environment /t REG_MULTI_SZ /d "ASPNETCORE_URLS=http://0.0.0.0:5123\0OABO_PASSWORD=choose-a-long-one"
net stop BookOrganizer
net start BookOrganizer
```

Other people with an account on that computer can read a password set this way, so do not use one you use elsewhere.

**macOS `.pkg`.** Add this to `~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist`, after the first
`<dict>`:

```xml
<key>EnvironmentVariables</key>
<dict>
    <key>ASPNETCORE_URLS</key>
    <string>http://0.0.0.0:5123</string>
    <key>OABO_PASSWORD</key>
    <string>choose-a-long-one</string>
</dict>
```

Then load the changed file:

```sh
launchctl bootout gui/$(id -u)/com.openaudible.bookorganizer.server
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist
```

**Started by hand.** Set `OABO_PASSWORD` in the environment and add `--host 0.0.0.0`.

If the computer has a firewall, allow TCP port 5123 in it. Then open `http://<the computer's name or address>:5123`.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/phone-dark.png">
  <img src="images/phone-light.png" alt="The web page on a phone: the library as covers, the series as shelves of book spines, and a preview on the Sort page with its Preview and Start sorting buttons.">
</picture>

### Beyond your home network

The password is sent without encryption (HTTP Basic). On a home network you trust, that is a fair choice. Anywhere else,
and always when the page can be reached from the internet, put a reverse proxy with HTTPS in front of it.
Wrong passwords are written to the log, at most once a minute, with the address they came from. Behind a proxy, that is
the proxy's address. The organizer does not limit how often somebody can try, so set a limit in the proxy.

**The proxy is on the same computer.** Let the organizer listen on `127.0.0.1` only, as it does at first, and set
`ALLOWED_HOSTS` to the name you open the page by, such as `books.example.com`. Nobody can then go around the proxy.

**The proxy is on another computer.** The organizer has to listen on `0.0.0.0`. Close port 5123 in the firewall to
everyone but the proxy.

## Other settings of the background service

Most things are chosen on the web page. A few are only set outside it, such as `WEBHOOK_URL` and `ALLOWED_HOSTS`, and
some can be fixed there, such as `SORT_SCHEDULE`. They go in the same place as the address and the password above. The
Docker guide lists [every variable](docker.md#settings).

**Installed with the script, or from a Linux package.** Add a line for each to `server.env`, then restart the service. Put
single quotes around a value with a space in it, and around a web address:

```sh
SORT_SCHEDULE='daily 03:00'
WEBHOOK_URL='https://hooks.example.com/your-address'
```

**Windows service.** `reg add` replaces everything that was set before. So name all your variables in one command, with
`\0` between them, and answer yes when it asks to overwrite. **If you leave out the password here, the page no longer
asks for one.** To see what is set now:

```bat
reg query HKLM\SYSTEM\CurrentControlSet\Services\BookOrganizer /v Environment
```

To set the address, the password and a schedule, and restart the service:

```bat
reg add HKLM\SYSTEM\CurrentControlSet\Services\BookOrganizer /v Environment /t REG_MULTI_SZ /d "ASPNETCORE_URLS=http://0.0.0.0:5123\0OABO_PASSWORD=choose-a-long-one\0SORT_SCHEDULE=daily 03:00"
net stop BookOrganizer
net start BookOrganizer
```

**macOS `.pkg`.** Add another `<key>` and `<string>` inside the same `<dict>` as the password, and load the file again as
shown above. Write `&` in an address as `&amp;`.

## Update

The organizer asks GitHub once a day whether there is a new version. When there is, a line at the foot of the sidebar
says so. Nothing is downloaded until you ask for it. The request says nothing about you or your books. To turn it off,
select the version number in the sidebar and use the switch **Look for new releases**.

Your settings, your history and your books stay as they are.

| What you have | How to update |
| --- | --- |
| Desktop app on Windows or Linux | Select the line in the sidebar, then **Update now**, then **Restart to update**. While a sort runs, the update waits for it. |
| Desktop app on macOS | Select the same line, then **Open the release page**. Download the new version and drag it over the old one. |
| Server, any installer | Run the [install command](#server-edition) again, or open the newer installer. |
| Plain archive | Unpack the new one and use it instead. If your settings folder is inside the old one, move it over first. |

**When you install a new version of the desktop app on Linux yourself,** quit the running one first, with **Quit** in its
title bar or its tray icon. It may be running without a window. Version 3 would otherwise just come back when you open the
new one; version 4 asks which of the two to run.

**From version 3 of the desktop app on Windows,** install the new version over the old one. Do not uninstall version 3
first: its uninstaller deletes your settings.

`book-organizer update` tells you whether there is a newer version, and the command that installs it. An update stops the
server for a moment. A sort it interrupts goes on with the next one, so nothing is lost.

Only the macOS `.pkg` does not restart the server when you open it yourself. If the server runs in the background,
restart it afterwards:

```sh
launchctl kickstart -k gui/$(id -u)/com.openaudible.bookorganizer.server
```

## Uninstall

Uninstalling never touches your audiobooks, in either folder. Your settings stay too, unless you ask for them to be
deleted.

**Desktop app**

| System | How |
| --- | --- |
| Windows | **Settings > Apps**, then **OpenAudible Book Organizer**. |
| macOS | Turn off **Start when I sign in**, then drag the app to the Trash. |
| Debian, Ubuntu | `sudo apt remove openaudible-book-organizer` |
| Fedora | `sudo dnf remove openaudible-book-organizer` |
| AppImage | Turn off **Start when I sign in**, then delete the file. |

**Server edition**

| System | How |
| --- | --- |
| Windows | **Settings > Apps**, then **OpenAudible Book Organizer Server**. Tick **Settings and history** to delete the settings of the service too. |
| macOS and Linux, installed with the script | The command below. |
| macOS `.pkg` | `sudo /usr/local/lib/book-organizer/uninstall.sh`, and delete the file in `~/Library/LaunchAgents` if you put it there. |
| Debian, Ubuntu | `sudo apt remove book-organizer`, or `sudo apt purge book-organizer` to delete the settings too. |
| Fedora | `sudo dnf remove book-organizer` |

The script can remove what it installed, and the packages as well. Add `--delete-settings` to delete the settings and the
history too:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh -s -- --uninstall
```

Your sorted library keeps one small file of the organizer's, `.openaudible-organizer`. It records which book is in which
folder. Leave it there if you may sort into that library again.

## Where your settings are

Each folder holds `settings.json` (what you chose) and `history.json` (earlier sorts). There may also be a
`settings.json.watched`, which remembers the files that were already there when the organizer looked for new books. It
can be deleted without harm.

| What you have | Folder |
| --- | --- |
| Desktop app on Windows | `%APPDATA%\openaudible-book-organizer` |
| Desktop app on macOS | `~/Library/Application Support/openaudible-book-organizer` |
| Desktop app on Linux | `~/.config/openaudible-book-organizer` |
| Server on Windows, as a service | `C:\ProgramData\Book Organizer` |
| Server on Windows, from the Start menu | `%LOCALAPPDATA%\Book Organizer Server` |
| Server on macOS, or on Linux with the script | `~/.local/share/book-organizer` |
| Server on Linux, from the `.deb` or `.rpm` | `/var/lib/book-organizer` |
| Plain archive, or started by hand | The folder you name after `--data` |
| Docker | The `data` folder beside `docker-compose.yml` |

The address and the password of a background service are kept apart from these:

| What you have | Where |
| --- | --- |
| macOS or Linux, installed with the script | `~/.config/book-organizer/server.env` |
| Linux, from the `.deb` or `.rpm` | `/etc/book-organizer/server.env` |
| macOS, from the `.pkg` | The `.plist` file in `~/Library/LaunchAgents` |
| Windows service | The registry, as [shown above](#other-settings-of-the-background-service) |

If something does not work, see [Troubleshooting](troubleshooting.md).

> **This is a test version.** It may have faults that the latest release does not have. It is not marked as the latest
> release, the Docker tag `latest` does not point to it, and the install scripts only take it when you name it.

Sorts the audiobooks you downloaded with OpenAudible into folders by author, series and book. The changes since the last
version are at the end of this page.

Press **Preview** on the Sort page before you sort with a test version. It shows what a sort would do and changes nothing.
If something is wrong, please [open an issue](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/issues) and say which version you used.

## Coming from version 3

- **Desktop app on Windows:** install this version over version 3. Do not uninstall version 3 first: its uninstaller
  deletes your settings.
- **Desktop app on Linux:** quit version 3 first, with **Quit** in its title bar or its tray icon. While it runs, opening
  the new one only brings the old one back.
- **Docker:** the [Docker guide](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/main/docs/docker.md#upgrade-from-3x) has the steps.
  Where they say `latest`, also in the `image:` line of `docker-compose.yml`, put the version at the top of this page: `latest`
  is the latest release, not this test version.
- **Your library:** the first sort, also an automatic one, [may move a few books](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/main/docs/how-it-works.md#libraries-sorted-by-version-3).

## Download

In the names below, `<version>` stands for the version at the top of this page.

**Desktop app,** with a window of its own. It needs Windows 10 or newer, or macOS 13 Ventura or newer:

| Your computer | File |
| --- | --- |
| Windows | `OpenAudible-Book-Organizer-<version>-windows-x64.exe` |
| Mac with Apple silicon | `OpenAudible-Book-Organizer-<version>-macos-arm64.dmg` |
| Mac with an Intel processor | `OpenAudible-Book-Organizer-<version>-macos-x64.dmg` |
| Debian, Ubuntu | `OpenAudible-Book-Organizer-<version>-linux-amd64.deb` |
| Fedora and others with `dnf` | `OpenAudible-Book-Organizer-<version>-linux-x86_64.rpm` |
| Any other Linux | `OpenAudible-Book-Organizer-<version>-linux-x86_64.AppImage` |

**Server,** a web page and a command line, without Docker:

| Your computer | File |
| --- | --- |
| Windows | `book-organizer-<version>-windows-x64-setup.exe` |
| Mac with Apple silicon | `book-organizer-<version>-macos-arm64.pkg` |
| Mac with an Intel processor | `book-organizer-<version>-macos-x64.pkg` |
| Debian, Ubuntu | `book-organizer-<version>-linux-x64.deb`, or `book-organizer-<version>-linux-arm64.deb` for ARM |
| Fedora and others with `dnf` | `book-organizer-<version>-linux-x64.rpm`, or `book-organizer-<version>-linux-arm64.rpm` for ARM |

**Server, without installing.** Unpack it and run it:

| Your computer | File |
| --- | --- |
| Windows | `book-organizer-<version>-win-x64.zip` |
| Mac with Apple silicon | `book-organizer-<version>-osx-arm64.tar.gz` |
| Mac with an Intel processor | `book-organizer-<version>-osx-x64.tar.gz` |
| Linux | `book-organizer-<version>-linux-x64.tar.gz`, or `book-organizer-<version>-linux-arm64.tar.gz` for ARM |

**Or let a script do it.** Put the version in both places. On macOS and Linux:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/download/<version>/install.sh | sh -s -- --version <version>
```

On Windows, in PowerShell:

```powershell
& ([scriptblock]::Create((irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/download/<version>/install.ps1))) -Version <version>
```

**Docker.** Use the exact version as the tag:

```sh
docker pull ghcr.io/orbitalteapot/openaudible-bookorganizer:<version>
```

### These files are not code-signed

Your system will say that it does not know who made them.

- **Windows** may show "Windows protected your PC". Choose **More info**, then **Run anyway**.
- **macOS** refuses to open the file the first time. Then open **System Settings > Privacy & Security** and choose
  **Open Anyway**.

`SHA256SUMS.txt` holds the checksum of every file, so you can see that yours is complete and unchanged. The install scripts
check it for you. The [install guide](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/main/docs/install.md#warnings-you-will-see) has the details.

## Go back to the latest release

Your settings and your library stay where they are. Install the [latest release](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest) over this version, or set
the Docker tag back to `latest`. With an install script, use the command above with the number of the latest release:
without a number, it keeps the test version when that is the newer one.
A layout you chose in the test version may be one an older version does not know.

If the latest release is still version 3, that is only a desktop app and a Docker image. It has no install script, no server
without Docker and no desktop `.rpm`. Uninstall those of this version [the usual way](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/blob/main/docs/install.md#uninstall), and what the script installed on macOS or
Linux with:

```sh
curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/download/<version>/install.sh | sh -s -- --uninstall
```

The guides are in the [README](https://github.com/orbitalteapot/OpenAudible-BookOrganizer#guides).

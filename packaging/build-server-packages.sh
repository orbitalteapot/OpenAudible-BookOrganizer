#!/usr/bin/env bash
# Makes the server edition's Windows setup, .deb and .rpm files out of the portable archives, so that
# what gets installed is exactly what the archives' own smoke test has run.
#
# Usage: packaging/build-server-packages.sh <version> <folder with the archives> <output folder>
#
# Packages whatever it finds of win-x64, linux-x64 and linux-arm64, on Linux. Needs makensis (Debian's
# "nsis") for Windows, nfpm (https://nfpm.goreleaser.com) for Linux, and unzip. The macOS .pkg can only
# be made on a Mac: packaging/macos/build-pkg.sh.
set -euo pipefail

if [ $# != 3 ]; then
    sed -n '2,/^set/{/^#/s/^# \{0,1\}//p}' "$0" >&2
    exit 2
fi

version=$1
archives=$(cd "$2" && pwd)
mkdir -p "$3"
output=$(cd "$3" && pwd)
packaging=$(cd "$(dirname "$0")" && pwd)

if ! [[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$ ]]; then
    echo "\"$version\" is not a version: use X.Y.Z or X.Y.Z-<pre-release>." >&2
    exit 2
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# Unpacks one archive and leaves its contents in $work/<rid>/app. Fails when there is no such archive.
unpack() {
    local rid=$1 name="book-organizer-$version-$1"
    mkdir "$work/$rid"
    if [ -f "$archives/$name.zip" ]; then
        unzip -q "$archives/$name.zip" -d "$work/$rid"
    elif [ -f "$archives/$name.tar.gz" ]; then
        tar -xzf "$archives/$name.tar.gz" -C "$work/$rid"
    else
        return 1
    fi

    mv "$work/$rid/$name" "$work/$rid/app"
    # How to run the portable version; each package brings its own.
    rm "$work/$rid/app/README.txt"
    # Whatever the umask was here, everybody can read and run the program and only root can change it.
    chmod -R u=rwX,go=rX "$work/$rid/app"
}

build_linux() {
    local rid=$1 arch=$2 stage="$work/$1" format
    mv "$stage/app/LICENSE" "$stage/LICENSE"
    cp "$packaging"/linux/* "$stage/"
    chmod 644 "$stage/LICENSE" "$stage/README" "$stage/book-organizer.service"

    for format in deb rpm; do
        (cd "$stage" && VERSION=$version NFPM_ARCH=$arch nfpm package \
            --config nfpm.yaml --packager "$format" --target "$output/book-organizer-$version-$rid.$format")
    done
}

# One line of the uninstaller for each path on standard input: Delete "$INSTDIR\wwwroot\index.html"
nsis_lines() {
    local path
    while IFS= read -r path; do
        # shellcheck disable=SC2016 # $INSTDIR is for the setup to fill in.
        printf '%s "$INSTDIR\\%s"\n' "$1" "${path//\//\\}"
    done
}

build_windows() {
    local app="$work/win-x64/app" lists="$work/win-x64" name
    name="book-organizer-$version-windows-x64-setup.exe"
    cp "$packaging/windows/README.txt" "$app/"
    # Notepad on older Windows shows a text file without carriage returns as one line.
    sed -i 's/\r$//; s/$/\r/' "$app/README.txt" "$app/LICENSE"

    # The uninstaller removes the files the setup brought, by name, and folders only once they are
    # empty. Removing whole folders would take along anything else in the one somebody picked.
    if find "$app" -name '*[!A-Za-z0-9._-]*' | grep -q .; then
        echo "A file name in the archive cannot be written into the setup script." >&2
        return 1
    fi
    {
        (cd "$app" && find . -type f -printf '%P\n' | LC_ALL=C sort) | nsis_lines Delete
        (cd "$app" && find . -mindepth 1 -type d -printf '%P\n' | LC_ALL=C sort -r) | nsis_lines RMDir
    } > "$lists/delete-files.nsh"

    makensis -V2 -WX \
        "-DVERSION=$version" "-DVERSION_NUMBERS=${version%%-*}.0" \
        "-DAPP=$app" "-DDELETE_FILES=$lists/delete-files.nsh" "-DOUTPUT=$output/$name" \
        "-DICON=$packaging/../electron-ui/build/icon.ico" \
        "$packaging/windows/setup.nsi"
}

built=0
if unpack win-x64; then
    build_windows
    built=1
fi
if unpack linux-x64; then
    build_linux linux-x64 amd64
    built=1
fi
if unpack linux-arm64; then
    build_linux linux-arm64 arm64
    built=1
fi

if [ "$built" = 0 ]; then
    echo "No archives of version $version in $archives." >&2
    exit 1
fi
ls -l "$output"

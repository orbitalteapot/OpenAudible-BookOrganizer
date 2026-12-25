#!/usr/bin/env bash
# Makes the server edition's macOS installer out of a portable archive. Only runs on a Mac.
#
# Usage: packaging/macos/build-pkg.sh <book-organizer-X.Y.Z-osx-arm64.tar.gz> <output folder>
#
# It puts the program in /usr/local/lib/book-organizer and "book-organizer" on the PATH. It starts
# nothing: README.txt beside the program says how to keep it running in the background.
set -euo pipefail

archive=${1:?Usage: packaging/macos/build-pkg.sh <archive> <output folder>}
output=${2:?Usage: packaging/macos/build-pkg.sh <archive> <output folder>}
here=$(cd "$(dirname "$0")" && pwd)

name=$(basename "$archive" .tar.gz)
if ! [[ $name =~ ^book-organizer-([0-9]+\.[0-9]+\.[0-9]+)(-[0-9A-Za-z.-]+)?-osx-(x64|arm64)$ ]]; then
    echo "$archive is not a portable archive for macOS." >&2
    exit 2
fi
numbers=${BASH_REMATCH[1]}
arch=${BASH_REMATCH[3]}
version=${name#book-organizer-}
version=${version%-osx-*}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

lib="$work/root/usr/local/lib"
mkdir -p "$lib" "$work/root/usr/local/bin" "$output"
tar -xzf "$archive" -C "$lib"
mv "$lib/$name" "$lib/book-organizer"
cp "$here/README.txt" "$here/uninstall.sh" "$here/com.openaudible.bookorganizer.server.plist" "$lib/book-organizer/"
chmod -R u=rwX,go=rX "$work/root"
chmod 755 "$lib/book-organizer/uninstall.sh"
ln -s ../lib/book-organizer/book-organizer "$work/root/usr/local/bin/book-organizer"

# Installer compares numbers only, so a pre-release counts as the version it leads up to.
pkgbuild --root "$work/root" --install-location / --ownership recommended \
    --identifier com.openaudible.bookorganizer.server --version "$numbers" \
    "$output/book-organizer-$version-macos-$arch.pkg"

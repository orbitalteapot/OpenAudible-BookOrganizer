#!/usr/bin/env bash
# Puts everything a release is made of in one folder, with its checksums, and stops when anything is
# missing or anything is there that nobody listed: install.sh, install.ps1 and the desktop app's own
# updates find these files by name.
#
# Usage: packaging/gather-release.sh <version> <folder with the build artifacts> <output folder>
set -euo pipefail

version=${1:?Usage: packaging/gather-release.sh <version> <artifacts> <output folder>}
artifacts=${2:?Usage: packaging/gather-release.sh <version> <artifacts> <output folder>}
output=${3:?Usage: packaging/gather-release.sh <version> <artifacts> <output folder>}
root=$(cd "$(dirname "$0")/.." && pwd)

desktop=OpenAudible-Book-Organizer-$version
server=book-organizer-$version
expected=(
    # Desktop. The .blockmap lets an update download only what changed, and the .yml files tell the
    # app what the newest version is; the Linux one covers all three packages.
    "$desktop-windows-x64.exe" "$desktop-windows-x64.exe.blockmap" latest.yml
    "$desktop-linux-x86_64.AppImage" "$desktop-linux-amd64.deb" "$desktop-linux-x86_64.rpm" latest-linux.yml
    "$desktop-macos-x64.dmg" "$desktop-macos-arm64.dmg"
    # Server
    "$server-windows-x64-setup.exe"
    "$server-linux-x64.deb" "$server-linux-x64.rpm" "$server-linux-arm64.deb" "$server-linux-arm64.rpm"
    "$server-macos-x64.pkg" "$server-macos-arm64.pkg"
    # Portable
    "$server-win-x64.zip" "$server-linux-x64.tar.gz" "$server-linux-arm64.tar.gz"
    "$server-osx-x64.tar.gz" "$server-osx-arm64.tar.gz"
    install.sh install.ps1
)

mkdir "$output"
find "$artifacts" -type f -exec mv --no-clobber --target-directory="$output" {} +
cp "$root/install.sh" "$root/install.ps1" "$output/"

if ! diff <(printf '%s\n' "${expected[@]}" | LC_ALL=C sort) <(cd "$output" && find . -type f -printf '%P\n' | LC_ALL=C sort); then
    echo "These are not the files a release has: \"<\" is missing, \">\" was not expected." >&2
    exit 1
fi

# What the app checks a download against. A file rebuilt after it was described could not be installed.
for info in latest.yml latest-linux.yml; do
    grep -Fxq "version: $version" "$output/$info" || { echo "$info is not about version $version." >&2; exit 1; }
    grep -q '^    sha512:' "$output/$info" || { echo "$info lists no files." >&2; exit 1; }
    while IFS=$'\t' read -r file checksum; do
        [ "$(openssl dgst -sha512 -binary "$output/$file" | base64 --wrap 0)" = "$checksum" ] ||
            { echo "$info has another checksum for $file." >&2; exit 1; }
    done < <(awk '$1 == "-" && $2 == "url:" { file = $3 } /^    sha512:/ { print file "\t" $2 }' "$output/$info")
done

# In the same folder as the files, so that "sha256sum --check --ignore-missing SHA256SUMS.txt" works
# where somebody downloaded them to.
(cd "$output" && sha256sum -- * > "$OLDPWD/SHA256SUMS.txt.new" && mv "$OLDPWD/SHA256SUMS.txt.new" SHA256SUMS.txt)
cat "$output/SHA256SUMS.txt"

#!/usr/bin/env bash
# Installs, starts and removes the server edition on this Mac: first with the .pkg, then with
# install.sh from a made-up release.
#
# Usage: packaging/macos/test-pkg.sh <the .pkg> <the portable archive it was made from>
#
# Meant for a build machine that is thrown away afterwards. Needs sudo without a password.
set -euo pipefail

package=${1:?Usage: packaging/macos/test-pkg.sh <package> <archive>}
archive=${2:?Usage: packaging/macos/test-pkg.sh <package> <archive>}
root=$(cd "$(dirname "$0")/../.." && pwd)
label=com.openaudible.bookorganizer.server
url=http://127.0.0.1:5123
name=$(basename "$archive" .tar.gz)
version=${name#book-organizer-}
version=${version%-osx-*}

check() { echo "ok: $1"; }
die() { echo "FAILED: $1" >&2; exit 1; }
until_healthy() {
    for _ in $(seq 60); do
        if curl --fail --silent --output /dev/null "$url/api/health"; then return 0; fi
        sleep 0.5
    done
    die "$1 does not answer"
}

# ── The .pkg ──────────────────────────────────────────────────────────────────
sudo installer -pkg "$package" -target /
[[ $(/usr/local/bin/book-organizer version) == *"$version"* ]] || die "\"version\" does not say $version"
check "the package installs the command"
[ "$(stat -f %Su:%Sg /usr/local/lib/book-organizer/book-organizer)" = root:wheel ] || die "the program can be changed by others"
check "and it belongs to root"

agent=$HOME/Library/LaunchAgents/$label.plist
plutil -lint "/usr/local/lib/book-organizer/$label.plist"
mkdir -p "$(dirname "$agent")"
cp "/usr/local/lib/book-organizer/$label.plist" "$agent"
launchctl bootstrap "gui/$(id -u)" "$agent"
until_healthy "the background service of the package"
check "it runs in the background as README.txt says"

sudo /usr/local/lib/book-organizer/uninstall.sh
rm "$agent"
if [ -e /usr/local/lib/book-organizer ] || [ -L /usr/local/bin/book-organizer ]; then die "the program is still there"; fi
check "it can be removed"

# ── install.sh ────────────────────────────────────────────────────────────────
work=$(mktemp -d)
mkdir -p "$work/download/$version" "$work/latest"
cp "$archive" "$work/download/$version/"
(cd "$work/download/$version" && shasum -a 256 -- *.tar.gz > SHA256SUMS.txt)
ln -s "../download/$version" "$work/latest/download"
python3 -m http.server --bind 127.0.0.1 --directory "$work" 8099 > /dev/null 2>&1 &
server=$!
trap 'kill $server; rm -rf "$work"' EXIT
sleep 2
export BOOK_ORGANIZER_TEST_RELEASES=http://127.0.0.1:8099

sh -s -- --server --yes --service < "$root/install.sh"
until_healthy "the background service of install.sh"
check "install.sh installs it and runs it in the background"

# Again, as for an update: the one that runs has to make room first.
service_pid() { launchctl print "gui/$(id -u)/$label" | sed -n 's/^[[:space:]]*pid = //p' | head -n 1; }
before=$(service_pid)
sh -s -- --server --yes --service < "$root/install.sh"
until_healthy "the background service after a second time"
after=$(service_pid)
if [ -z "$after" ] || [ "$after" = "$before" ]; then die "the service was not restarted (pid $before, then $after)"; fi
check "a second time, it replaces the one that runs"
sh -s -- --uninstall --delete-settings < "$root/install.sh"
if [ -e "$HOME/.local/bin/book-organizer" ] || [ -e "$agent" ]; then die "install.sh leaves the program behind"; fi
if curl --silent --output /dev/null "$url/api/health"; then die "the service still runs"; fi
check "and removes it"

# ── Next to another one ───────────────────────────────────────────────────────
sh -s -- --server --yes < "$root/install.sh"
"$HOME/.local/bin/book-organizer" serve --data "$work/other" > /dev/null 2>&1 &
other=$!
trap 'kill $server $other; rm -rf "$work"' EXIT
until_healthy "the other one"
if sh -s -- --server --yes --service < "$root/install.sh"; then die "it says that all is well on a port that is taken"; fi
if [ -e "$agent" ]; then die "it sets up a service that cannot start"; fi
check "a port another one has is refused"
sh -s -- --server --yes --service --port 5124 < "$root/install.sh"
curl --fail --silent --output /dev/null http://127.0.0.1:5124/api/health || die "it does not answer on another port"
check "another port works beside it"
sh -s -- --uninstall < "$root/install.sh"

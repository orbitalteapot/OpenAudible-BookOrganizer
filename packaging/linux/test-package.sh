#!/usr/bin/env bash
# Installs a .deb or .rpm of the server edition the way its README says, and checks that the service
# sorts, survives an update, and leaves the settings behind when it is removed.
#
# Usage: packaging/linux/test-package.sh <package> [newer package]
#
# Changes the computer it runs on: users, services and /home/book-organizer-test. Meant for a build
# machine or a container that is thrown away afterwards. Needs root, systemd and curl.
set -euo pipefail

package=${1:?Usage: packaging/linux/test-package.sh <package> [newer package]}
newer=${2:-}
url=http://127.0.0.1:5123
person=book-organizer-test
home=/home/$person
settings=/var/lib/book-organizer/settings.json

check() { echo "ok: $1"; }

die() {
    echo "FAILED: $1" >&2
    journalctl --no-pager --lines 40 --unit book-organizer >&2 || true
    exit 1
}

expect() {
    [ "$2" = "$3" ] || die "$1: expected \"$3\", got \"$2\""
    check "$1"
}

# Fails when the package manager does, as well as when what it needs cannot be had.
install_package() {
    case $1 in
        *.deb) DEBIAN_FRONTEND=noninteractive apt-get install --yes "$(realpath "$1")" ;;
        *.rpm) dnf install --assumeyes "$(realpath "$1")" ;;
        *) die "$1 is neither a .deb nor a .rpm" ;;
    esac
}

remove_package() {
    case $package in
        *.deb) apt-get remove --yes book-organizer ;;
        *.rpm) dnf remove --assumeyes book-organizer ;;
    esac
}

until_healthy() {
    for _ in $(seq 60); do
        if book-organizer health --url "$url"; then
            return 0
        fi
        sleep 0.5
    done
    die "the service does not answer"
}

# version of a package file name: book-organizer-4.0.0-linux-x64.deb
version_of() { basename "$1" | sed -E 's/^book-organizer-(.*)-linux-(x64|arm64)\.(deb|rpm)$/\1/'; }

runs_version() { [[ $(book-organizer version) == *"$(version_of "$1")"* ]] || die "\"version\" does not say $(version_of "$1")"; }

api() { curl --fail-with-body --silent --show-error --request "$1" --header 'Content-Type: application/json' --data "$3" "$url$2"; }

# ── Installed, not started ────────────────────────────────────────────────────
install_package "$package"
runs_version "$package"
check "the command is on the PATH"
expect "the service is not enabled by itself" "$(systemctl is-enabled book-organizer || true)" disabled
expect "nor started" "$(systemctl is-active book-organizer || true)" inactive
expect "only root can read the file passwords go in" "$(stat -c '%U %a' /etc/book-organizer/server.env)" "root 600"

systemctl enable --now book-organizer
until_healthy
check "the service answers"
curl --fail --silent "$url/" | grep -q '<div id="root"' || die "the web page is not served"
check "the web page is served"
pid=$(systemctl show --property MainPID --value book-organizer)
expect "it runs as its own user" "$(stat -c %U "/proc/$pid")" book-organizer
for address in $(hostname -I); do
    # An IPv6 address needs brackets.
    [[ $address == *:* ]] && address="[$address]"
    if curl --silent --max-time 5 --output /dev/null "http://$address:5123/api/health"; then
        die "the page can be opened from the network at $address"
    fi
done
check "only this computer can open the page"

# ── A home folder is closed to it, until it runs as that person ───────────────
useradd --create-home "$person"
chmod 750 "$home"
mkdir "$home/books" "$home/library"
printf 'audio' > "$home/books/B001.m4b"
printf 'Title,Author,Series Name,Series Sequence,File name\nFirst Study,Ann Author,Studies,1,B001\n' > "$home/books.csv"
chown -R "$person:" "$home"

mkdir -p /etc/systemd/system/book-organizer.service.d
printf '[Service]\nUser=%s\nGroup=%s\n' "$person" "$(id -gn "$person")" \
    > /etc/systemd/system/book-organizer.service.d/override.conf
systemctl daemon-reload
systemctl restart book-organizer
until_healthy
api PUT /api/settings "{\"csvPath\":\"$home/books.csv\",\"sourcePath\":\"$home/books\",\"destinationPath\":\"$home/library\"}" > /dev/null
check "it can be run as the person the books belong to"
expect "the settings are theirs" "$(stat -c %U "$settings")" "$person"

api POST /api/sort/start '{}' > /dev/null
sorted="$home/library/Ann Author/Studies/Book 1/First Study.m4b"
for _ in $(seq 40); do
    [ -f "$sorted" ] && break
    sleep 0.25
done
expect "it sorts" "$(cat "$sorted")" audio
expect "the sorted book is theirs too" "$(stat -c %U "$sorted")" "$person"

# ── Updated ───────────────────────────────────────────────────────────────────
echo '#kept' >> /etc/book-organizer/server.env
if [ -n "$newer" ]; then
    install_package "$newer"
    runs_version "$newer"
    until_healthy
    [ "$(systemctl show --property MainPID --value book-organizer)" != "$pid" ] || die "the service still runs the old version"
    check "the running service is updated"
    expect "its configuration is kept" "$(tail -n 1 /etc/book-organizer/server.env)" "#kept"
    curl --fail --silent "$url/api/settings" | grep -q "$home/library" || die "the settings are lost"
    check "the settings are kept"
fi

# ── Removed ───────────────────────────────────────────────────────────────────
remove_package
expect "the service is stopped" "$(systemctl is-active book-organizer || true)" inactive
if [ -e /usr/bin/book-organizer ] || [ -e /usr/libexec/book-organizer ]; then die "the program is still there"; fi
check "the program is gone"
[ -f "$settings" ] || die "the settings are gone"
check "the settings stay"

if [[ $package == *.deb ]]; then
    apt-get purge --yes book-organizer
    if [ -e /var/lib/book-organizer ] || [ -e /etc/book-organizer ]; then die "\"purge\" leaves files behind"; fi
    check "\"purge\" removes them"
fi
expect "the library is untouched" "$(cat "$sorted")" audio
expect "and so is the source" "$(cat "$home/books/B001.m4b")" audio

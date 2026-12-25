#!/usr/bin/env bash
# Checks install.sh against a made-up release on this computer: that it installs, updates and
# removes, and above all that it changes nothing when a download is not what it should be.
#
# Usage: packaging/test-install.sh [shell]     the shell to run it with; "sh" by default
#
# Works in a temporary folder that stands in for the home folder. Run it as an ordinary user, on
# Linux. Needs python3 and jq, and Docker Compose for the last part; no container is started.

# shellcheck disable=SC2015,SC2016 # "die" never returns, and the dollar signs in quotes are meant as such.
set -euo pipefail

read -ra shell <<< "${1:-sh}"
script=$(cd "$(dirname "$0")/.." && pwd)/install.sh
work=$(mktemp -d)
releases=$work/releases
log=$work/requests
server=
trap 'kill $server 2> /dev/null || true; rm -rf "$work"' EXIT

[ "$(id -u)" != 0 ] || { echo "Run this as an ordinary user." >&2; exit 2; }

check() { echo "ok: $1"; }
die() {
    echo "FAILED: $1" >&2
    [ ! -f "$work/output" ] || cat "$work/output" >&2
    exit 1
}

# Runs the script the way "curl | sh" does. Its output goes to $work/output, its exit code to $status.
install() {
    status=0
    # setsid: no terminal to ask on, as in a cron job.
    env -i PATH="$test_path" HOME="$home" TMPDIR="$work/tmp" ${OABO_PASSWORD:+OABO_PASSWORD="$OABO_PASSWORD"} \
        BOOK_ORGANIZER_TEST_RELEASES="${releases_url-$url}" \
        setsid --wait "${shell[@]}" -s -- "$@" < "$script" > "$work/output" 2>&1 || status=$?
}

expect() { [ "$2" = "$3" ] || die "$1: expected \"$3\", got \"$2\""; check "$1"; }
says() { grep -Fq -- "$2" "$work/output" || die "$1: \"$2\" is not in what it said"; check "$1"; }
everything_in() { (cd "$1" && find . -printf '%P %s %l\n' | LC_ALL=C sort); }
nothing_left_behind() {
    [ -z "$(ls -A "$work/tmp")" ] || die "temporary files are left: $(ls -A "$work/tmp")"
    ! compgen -G "$home/.local/lib/.book-organizer.*" > /dev/null || die "an unpacked download is left"
}

# ── A made-up release ─────────────────────────────────────────────────────────
case $(uname -m) in
    x86_64) rid=linux-x64 ;;
    *) rid=linux-arm64 ;;
esac

# $1 version, $2 what the program does
make_release() {
    local name=book-organizer-$1-$rid folder=$releases/download/$1
    mkdir -p "$folder" "$work/pack/$name/wwwroot"
    printf '%s\n' "$2" > "$work/pack/$name/book-organizer"
    echo "page of $1" > "$work/pack/$name/wwwroot/index.html"
    chmod 755 "$work/pack/$name/book-organizer"
    tar -czf "$folder/$name.tar.gz" -C "$work/pack" "$name"
    (cd "$folder" && sha256sum -- *.tar.gz > SHA256SUMS.txt)
}
# $1 version
make_latest() {
    mkdir -p "$releases/latest"
    ln -sfn "../download/$1" "$releases/latest/download"
}
program() { printf '#!/bin/sh\n[ "$1" != version ] || echo "Book Organizer %s"' "$1"; }

make_release 4.0.0 "$(program 4.0.0)"
make_release 4.1.0 "$(program 4.1.0)"
make_latest 4.0.0
mkdir "$work/tmp" "$work/tools"

cat > "$work/server.py" << 'PYTHON'
import functools, http.server, os, sys

class Handler(http.server.SimpleHTTPRequestHandler):
    """Serves files, and breaks the connection halfway through any that has a ".cut" file beside it."""
    def copyfile(self, source, output):
        if os.path.exists(getattr(source, "name", "") + ".cut"):
            output.write(source.read(os.path.getsize(source.name) // 2))
            self.close_connection = True
        else:
            super().copyfile(source, output)

    def log_message(self, format, *args):
        with open(sys.argv[2], "a") as log:
            log.write(self.path + "\n")

server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Handler, directory=sys.argv[1]))
print(server.server_port, flush=True)
server.serve_forever()
PYTHON
touch "$log"
python3 "$work/server.py" "$releases" "$log" > "$work/port" &
server=$!
while [ ! -s "$work/port" ]; do sleep 0.1; done
url=http://127.0.0.1:$(cat "$work/port")
test_path=$PATH

# ── Half a script does nothing ────────────────────────────────────────────────
home=$work/home
mkdir "$home"
size=$(stat -c %s "$script")
for cut in $(seq 1 997 "$size") $(seq $((size - 120)) $((size - 2))); do
    head -c "$cut" "$script" > "$work/cut.sh"
    env -i PATH="$PATH" HOME="$home" TMPDIR="$work/tmp" BOOK_ORGANIZER_TEST_RELEASES="$url" \
        setsid --wait "${shell[@]}" -s -- --server --yes < "$work/cut.sh" > /dev/null 2>&1 || true
    [ -z "$(ls -A "$home")" ] && [ ! -s "$log" ] || die "the first $cut of $size bytes did something"
done
check "a script cut short does nothing"

# ── Options ───────────────────────────────────────────────────────────────────
install --help
expect "--help works" "$status" 0
install --yes
expect "it does not guess what to install" "$status" 2
install --server --docker
expect "one edition at a time" "$status" 2
install --sevrer
expect "an unknown option is refused" "$status" 2
install --server --version '4.0.0/../../x'
expect "so is a version that is not one" "$status" 2
install --server --port 99999
expect "and a port that is not one" "$status" 2
releases_url=http://example.com install --server
expect "the test address cannot be an ordinary HTTP server" "$status" 1
[ -z "$(ls -A "$home")" ] && [ ! -s "$log" ] || die "a refused command did something"
check "and none of these did anything"

# ── Install, update, remove ───────────────────────────────────────────────────
installed=$home/.local/bin/book-organizer
install --server --yes
expect "it installs" "$status" 0
expect "the latest release" "$("$installed" version)" "Book Organizer 4.0.0"
nothing_left_behind
[ ! -e "$home/.config/systemd" ] || die "a service was set up without asking for one"
check "and nothing more than that"

before=$(everything_in "$home")
install
expect "running it again changes nothing" "$status:$(everything_in "$home")" "0:$before"

mkdir -p "$home/.local/share/book-organizer"
echo '{}' > "$home/.local/share/book-organizer/settings.json"
echo '[]' > "$home/.local/share/book-organizer/history.json"
echo mine > "$home/.local/share/book-organizer/mine.txt"
make_latest 4.1.0
before=$(everything_in "$home")

unchanged() {
    [ "$status" = 1 ] || die "$1: it ended with $status"
    [ "$(everything_in "$home")" = "$before" ] || die "$1: something was changed"
    nothing_left_behind
    check "$1 changes nothing"
}
file=$releases/download/4.1.0/book-organizer-4.1.0-$rid.tar.gz
cp "$file" "$work/good"
cp "$releases/download/4.1.0/SHA256SUMS.txt" "$work/good-sums"

make_release 4.1.0 "$(program 6.6.6)"
cp "$work/good-sums" "$releases/download/4.1.0/SHA256SUMS.txt"
install --server --yes
unchanged "a file other than the one the release lists"
says "and it says why" "checksum is not the one"

head -c 100 "$work/good" > "$file"
install --server --yes
unchanged "half a file"
cp "$work/good" "$file"
touch "$file.cut"
install --server --yes
unchanged "a connection that breaks"
rm "$file.cut"

sums=$releases/download/4.1.0/SHA256SUMS.txt
for bad in "4.1.0;touch\${IFS}pwned" '../../../4.1.0' '$(touch pwned)' '4.1.0 -o x'; do
    sed "s|book-organizer-4.1.0|book-organizer-${bad//&/\\&}|" "$work/good-sums" > "$sums"
    install --server --yes
    unchanged "a file name with \"$bad\" in it"
done
echo '<html>not found</html>' > "$sums"
install --server --yes
unchanged "a web page in place of the checksums"
cp "$work/good-sums" "$sums"

make_release 4.1.0 $'#!/bin/sh\necho "Couldn\'t find a valid ICU package" >&2; exit 134'
install --server --yes
unchanged "a program that does not run here"
says "and it says what is missing" "libicu"
cp "$work/good" "$file"
cp "$work/good-sums" "$sums"

install
expect "it updates, without being told what" "$status:$("$installed" version)" "0:Book Organizer 4.1.0"
expect "to the new page" "$(cat "$home/.local/lib/book-organizer/wwwroot/index.html")" "page of 4.1.0"
nothing_left_behind
expect "and keeps the settings" "$(cat "$home/.local/share/book-organizer/settings.json")" "{}"

make_latest 4.0.0
install --server --yes
expect "it does not go back to an older release" "$status:$("$installed" version)" "0:Book Organizer 4.1.0"
install --server --yes --version 4.0.0
expect "unless that is asked for" "$status:$("$installed" version)" "0:Book Organizer 4.0.0"

install --uninstall
expect "it removes the program" "$status" 0
[ ! -e "$installed" ] && [ ! -L "$installed" ] && [ ! -e "$home/.local/lib/book-organizer" ] || die "the program is still there"
expect "but not the settings" "$(ls "$home/.local/share/book-organizer")" $'history.json\nmine.txt\nsettings.json'
says "and says where they are" "still in $home/.local/share/book-organizer."
install --uninstall
expect "a second time there is nothing to remove" "$status:$(ls "$home/.local/share/book-organizer")" $'1:history.json\nmine.txt\nsettings.json'
install --uninstall --delete-settings
expect "but the settings it left can still be deleted" "$status:$(ls "$home/.local/share/book-organizer")" 0:mine.txt
install --uninstall --delete-settings
expect "once" "$status" 1
echo '{}' > "$home/.local/share/book-organizer/settings.json"
install --server --yes
install --uninstall --delete-settings
expect "with --delete-settings, only what is not its own is left" "$(ls "$home/.local/share/book-organizer")" mine.txt

mkdir -p "$home/.local/lib/book-organizer" "$home/.local/bin"
echo mine > "$home/.local/lib/book-organizer/notes"
before=$(everything_in "$home")
install --server --yes
unchanged "somebody else's folder where the program goes"
rm -r "$home/.local"

# ── The background service ────────────────────────────────────────────────────
# As on a Mac, because that needs no more than these stand-ins. Nothing is started.
mkdir "$work/mac"
printf '#!/bin/sh\ncase $1 in -s) echo Darwin ;; *) exec %s "$@" ;; esac\n' "$(command -v uname)" > "$work/mac/uname"
printf '#!/bin/sh\necho "$1" >> "%s"\n' "$work/launchctl-calls" > "$work/mac/launchctl"
printf '#!/bin/sh\n' > "$work/mac/sleep"
chmod 755 "$work"/mac/*
started() { grep -c '^bootstrap$' "$work/launchctl-calls" || true; }

linux_rid=$rid
rid=osx-${rid#linux-}
make_release 4.0.0 "$(program 4.0.0)"
make_release 4.1.0 "$(program 4.1.0)"
make_latest 4.0.0
test_path=$work/mac:$PATH
free_port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')

install --server --yes --service --port "$free_port"
expect "it sets up the background service" "$status:$(started)" 0:1
make_latest 4.1.0
settings=$home/.config/book-organizer/server.env
sed -i "s/:$free_port\$/:${url##*:}/" "$settings"
install
expect "a service whose port is taken is not started" "$status:$(started)" 1:1
says "and it says what to do" "Set another one in $settings, then run this again."
sed -i "s/:${url##*:}\$/:$free_port/" "$settings"
install
expect "doing that starts it" "$status:$(started):$("$installed" version)" "0:2:Book Organizer 4.1.0"
install
expect "and after that there is nothing left to do" "$status:$(started)" 0:2
says "as it says" "Nothing to do"
install --uninstall --delete-settings
expect "removing it leaves nothing" "$status:$(find "$home" -type f)" 0:

rm -rf "${home:?}"/{.config,.local,Library}
rid=$linux_rid
make_latest 4.0.0
test_path=$PATH

# ── Docker ────────────────────────────────────────────────────────────────────
real_docker=$(command -v docker) || { echo "No Docker here, so that part was not checked."; exit 0; }

# Stands in for Docker, except to read the file back.
cat > "$work/tools/docker" << SHIM
#!/bin/sh
echo "\$PWD: docker \$*" >> "$work/docker-calls"
case "\$*" in
    *config*) exec "$real_docker" "\$@" ;;
    inspect*) echo healthy ;;
esac
SHIM
chmod 755 "$work/tools/docker"
test_path=$work/tools:$PATH

source="$work/it's \$HOME \"&\" #1: ü"
destination=$work/library
mkdir "$source" "$destination" "$work/exports"
touch "$work/exports/my books.csv" "$destination/mine"

install --docker --yes --source "$source" --destination "$destination/missing"
expect "a library that is not there is refused" "$status" 1
[ ! -e "$home/book-organizer" ] || die "it wrote something all the same"
check "before anything is written"

mkdir "$source/sorted"
ln -s "$source" "$work/link"
for inside in "$source" "$source/sorted" "$work/link/sorted"; do
    install --docker --yes --source "$source" --destination "$inside"
    expect "so is one that is the source or in it" "$status:$(grep -c 'cannot be OpenAudible' "$work/output")" 1:1
done
rmdir "$source/sorted"
[ ! -e "$home/book-organizer" ] || die "it wrote something all the same"

# As it is typed at a question, where no shell has filled it in.
touch "$home/books.csv"
# shellcheck disable=SC2088
install --docker --yes --no-start --source "$source" --destination "$destination" --export '~/books.csv'
expect "an export right in the home folder is found" "$status:$(grep -cF "source: '$home'" "$home/book-organizer/docker-compose.yml")" 0:1
rm -r "$home/book-organizer" "$home/books.csv"

mkdir "$work/OpenAudible" "$work/OpenAudible/books" "$work/OpenAudible/art"
install --docker --yes --no-start --source "$work/OpenAudible/books" --destination "$destination"
expect "the covers beside the books are passed in as well" \
    "$status:$(grep -A 2 -F "source: '$work/OpenAudible/art'" "$home/book-organizer/docker-compose.yml" | tr -d ' \n')" "0:source:'$work/OpenAudible/art'target:/artread_only:true"
rm -r "$home/book-organizer"

install --docker --yes --source "$source" --destination "$destination" --export "$work/exports/my books.csv" --port 8123
expect "it sets up a container" "$status" 0
# What Compose makes of the file. It writes each dollar sign twice, as in the file.
config() {
    (cd "$home/book-organizer" && "$real_docker" compose config --format json) |
        jq -r ".services[\"book-organizer-web\"] | $1" | sed 's/\$\$/$/g'
}
expect "with the folders as they are" "$(config '.volumes[] | [.source, .target, .read_only] | @tsv')" \
    "$(printf '%s\t%s\t%s\n' "$home/book-organizer/data" /data "" "$source" /source true "$destination" /destination "" "$work/exports" /export true)"
expect "and the export" "$(config .environment.CSV_PATH)" "/export/my books.csv"
expect "as the person running it" "$(config '.environment | "\(.PUID):\(.PGID)"')" "$(id -u):$(id -g)"
expect "for this computer only" "$(config '.ports[0] | "\(.host_ip):\(.published)"')" "127.0.0.1:8123"
expect "with this computer's time zone, or a real one" "$(config '.environment.TZ | test("^[A-Z][A-Za-z_/+-]+$")')" true
expect "without a password" "$(config '.environment.OABO_PASSWORD')" null
grep -Fqx "$home/book-organizer: docker compose up -d" "$work/docker-calls" || die "it was not started"
check "and starts it"

before=$(everything_in "$home")
: > "$work/docker-calls"
install
expect "running it again updates it" "$status:$(grep -cE 'compose (pull|up -d)$' "$work/docker-calls")" 0:2
expect "and leaves the file alone" "$(everything_in "$home")" "$before"
install --docker --yes --source "$source" --destination "$destination"
expect "it does not write over the file" "$status" 1

install --docker --yes --version 4.0.0
expect "a version asked for by number is written into it" "$status:$(config .image)" "0:ghcr.io/orbitalteapot/openaudible-bookorganizer:4.0.0"
says "and it says that it stays there" "stays with it"
install
expect "also the next time" "$status:$(config .image)" "0:ghcr.io/orbitalteapot/openaudible-bookorganizer:4.0.0"
says "instead of calling that up to date" "stays with it"
sed -i 's/:4\.0\.0$/:latest/' "$home/book-organizer/docker-compose.yml"
expect "and nothing else in the file is changed" "$(everything_in "$home")" "$before"

install --uninstall
grep -q 'docker compose down$' "$work/docker-calls" || die "the container was not removed"
expect "removing it keeps the folder" "$status:$(everything_in "$home")" "0:$before"
install --uninstall --delete-settings
expect "unless told otherwise" "$status:$(ls -A "$home")" "0:"

install --docker --yes --no-start --lan --source "$source" --destination "$destination"
expect "--lan opens it to the network" "$(config '.ports[0] | "\(.host_ip):\(.published)"')" "null:5123"
made_up=$(config .environment.OABO_PASSWORD)
expect "with a password of its own" "${#made_up}" 20
says "which it shows" "Password:  $made_up"
expect "in a file only its owner can read" "$(stat -c %a "$home/book-organizer/.env")" 600
rm -r "$home/book-organizer"

OABO_PASSWORD='with$(space) ' install --docker --yes --no-start --lan --source "$source" --destination "$destination"
expect "a password that would need quoting is refused" "$status" 2
OABO_PASSWORD=correct-horse install --docker --yes --no-start --lan --source "$source" --destination "$destination"
expect "one that does not is used" "$(config .environment.OABO_PASSWORD)" correct-horse
! grep -q correct-horse "$work/output" || die "it shows a password it was given"
check "and not shown"

mkdir -p "$work/other"
echo 'services: {}' > "$work/other/docker-compose.yml"
install --docker --yes --dir "$work/other"
expect "somebody's own docker-compose.yml is left alone" "$status:$(cat "$work/other/docker-compose.yml")" "1:services: {}"
expect "the library was never touched" "$(everything_in "$destination")" "$(printf ' 4096 \nmine 0 ')"

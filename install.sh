#!/bin/sh
# Installs, updates or removes the OpenAudible Book Organizer on macOS, Linux or a NAS.
#
#   curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh
#
# With no options it asks. "sh -s -- --help" in place of "sh" lists the options for doing it unattended.
#
# What it does and does not do:
#   - Downloads come from this project's GitHub releases over HTTPS and are checked against the
#     release's SHA256SUMS.txt before they are unpacked or run. That catches a damaged or swapped
#     download; it cannot tell whether the release itself is honest.
#   - It works without root. The one thing that needs it (--system) says so and shows each command.
#   - It never writes to, moves or deletes anything in the audiobook folders.
#   - The web page can only be opened on this computer unless you choose otherwise, and then it gets
#     a password.
#
# For this project's own tests, BOOK_ORGANIZER_TEST_RELEASES replaces the address the releases are
# taken from. It has to be HTTPS, or a server on this computer. Nobody else has a reason to set it.

# Only definitions until the last line, so that a download cut short does nothing at all.
set -eu

releases=https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases
readme=https://github.com/orbitalteapot/OpenAudible-BookOrganizer#readme
image=ghcr.io/orbitalteapot/openaudible-bookorganizer
installer=$releases/latest/download/install.sh

# The first line of the docker-compose.yml written here.
compose_marker='# OpenAudible Book Organizer, written by its install.sh.'
label=com.openaudible.bookorganizer.server

# In the program's folder while an installation is not finished, so that running this again goes on with it.
unfinished=.unfinished

usage() {
    cat << 'USAGE'
Installs, updates or removes the OpenAudible Book Organizer. Run it again to update.

  --server            The program itself: web page and command line, in your home folder
  --docker            The same in a Docker container
  --version X.Y.Z     This version instead of the latest release
  -y, --yes           Ask nothing; what is not given below keeps its default
  -h, --help          This text

Who can open the web page (default: only this computer)
  --port N            Port of the web page (default 5123)
  --lan               Let the rest of your network open it, with a password: the one in the
                      OABO_PASSWORD environment variable, or a new one that is shown once

With --server
  --service           Keep it running in the background, starting when you sign in
  --no-service        Do not (the default with --yes)
  --system            Install the .deb, .rpm or .pkg for the whole computer instead. Uses root
  --run-as USER       With --system, on Linux: the user the service runs as, usually you

With --docker
  --source DIR        The folder OpenAudible saves its books in. Only ever read
  --destination DIR   The library to sort into. Must exist
  --export FILE       The export from OpenAudible (default: books.csv in the data folder)
  --dir DIR           Where docker-compose.yml goes (default ~/book-organizer)
  --puid N, --pgid N  Who the sorted books belong to (default: you)
  --no-start          Write the file, and leave starting it to you

  --uninstall         Remove it. Settings and history stay, and your audiobooks are never touched
  --delete-settings   With --uninstall: delete the settings and the history as well
USAGE
}

# ── Small things ──────────────────────────────────────────────────────────────

say() { printf '%s\n' "$*"; }
warn() { printf 'Note: %s\n' "$*" >&2; }

die() {
    printf 'Error: %s\n' "$*" >&2
    exit 1
}

usage_error() {
    printf 'Error: %s\nRun it with --help to see the options.\n' "$*" >&2
    exit 2
}

have() { command -v "$1" > /dev/null 2>&1; }

# Asks on the terminal, as the script itself may be what is on standard input. $1 question,
# $2 default. The answer is left in $reply.
ask() {
    printf '%s%s ' "$1" "${2:+ [$2]}" > /dev/tty
    IFS= read -r reply < /dev/tty || die "Canceled."
    reply=${reply:-${2:-}}
}

# $1 question, $2 "yes" or "no" for an empty answer.
confirm() {
    while :; do
        if [ "$2" = yes ]; then ask "$1 (Y/n)"; else ask "$1 (y/N)"; fi
        case ${reply:-$2} in
            [Yy] | [Yy][Ee][Ss]) return 0 ;;
            [Nn] | [Nn][Oo]) return 1 ;;
        esac
    done
}

as_root() {
    if [ "$(id -u)" = 0 ]; then
        "$@"
    else
        have sudo || die "This needs root, and there is no sudo here. Run it again as root."
        # Not mixed with what the command prints, which may be going to a file.
        say "As root: $*" >&2
        sudo -- "$@"
    fi
}

work=
staging=
cleanup() {
    if [ -n "$work" ]; then rm -rf -- "$work"; fi
    if [ -n "$staging" ]; then rm -rf -- "$staging"; fi
}

make_work_folder() {
    [ -n "$work" ] || work=$(mktemp -d "${TMPDIR:-/tmp}/book-organizer.XXXXXX")
}

is_version() {
    printf '%s\n' "$1" | LC_ALL=C grep -Eqx '[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z][0-9A-Za-z.-]*)?'
}

is_number() {
    case $1 in
        '' | *[!0-9]* | ???????????*) return 1 ;;
    esac
}

# ── Downloading ───────────────────────────────────────────────────────────────

choose_releases() {
    protocols='=https'
    [ -n "${BOOK_ORGANIZER_TEST_RELEASES:-}" ] || return 0

    releases=$BOOK_ORGANIZER_TEST_RELEASES
    case $releases in
        https://*) ;;
        http://127.0.0.1:*) protocols='=http' ;;
        *) die "BOOK_ORGANIZER_TEST_RELEASES has to start with https:// or http://127.0.0.1:" ;;
    esac
    warn "This is a test. Downloading from $releases, not from the project's releases."
}

# $1 address, $2 file
download() {
    curl --fail --silent --show-error --location --proto "$protocols" --proto-redir "$protocols" \
        --tlsv1.2 --connect-timeout 20 --retry 2 --output "$2" -- "$1"
}

# Finds the file of the release that ends in $1, such as "-linux-x64.tar.gz", downloads it to the work
# folder and checks it. Leaves its version in $new_version and its path in $package.
#
# Downloads nothing when that is $old_version, the one installed. Ends here when the one installed is
# ahead of the latest release: someone trying a pre-release.
fetch() {
    have curl || die "This needs curl. Install it, then run this again."
    make_work_folder

    # The checksums of a release name its files, and those carry the version. So the latest one is
    # found without asking anybody else.
    if [ -n "$version" ]; then folder=$releases/download/$version; else folder=$releases/latest/download; fi
    download "$folder/SHA256SUMS.txt" "$work/SHA256SUMS.txt" ||
        die "Could not download the list of files${version:+ of version $version}. Check the connection${version:+ and the version}, then try again."

    suffix=$(printf '%s' "$1" | sed 's/\./\\./g')
    line=$(LC_ALL=C grep -E "^[0-9a-f]{64} [ *]book-organizer-[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$suffix\$" "$work/SHA256SUMS.txt") ||
        die "This release has no file for this computer (book-organizer-...$1)."
    [ "$(printf '%s\n' "$line" | wc -l)" -eq 1 ] || die "The release lists more than one file for this computer."

    expected=${line%% *}
    name=${line##*[ *]}
    new_version=${name#book-organizer-}
    new_version=${new_version%"$1"}
    is_version "$new_version" || die "The release has a version number that cannot be right."
    [ -z "$version" ] || [ "$version" = "$new_version" ] ||
        die "Asked for version $version, but the release holds $new_version."

    if [ -z "$version" ] && [ -n "$old_version" ] && is_later "$old_version" "$new_version"; then
        say "Version $old_version is installed, which is newer than the latest release ($new_version). Nothing to do."
        exit 0
    fi
    package=
    [ "$old_version" != "$new_version" ] || return 0

    package=$work/$name
    say "Downloading $name"
    download "$releases/download/$new_version/$name" "$package" ||
        die "The download failed. Nothing was changed; try again."

    if have sha256sum; then
        actual=$(sha256sum < "$package")
    elif have shasum; then
        actual=$(shasum -a 256 < "$package")
    else
        die "There is neither sha256sum nor shasum here to check the download with. Nothing was changed."
    fi
    if [ "${actual%% *}" != "$expected" ]; then
        die "The download is damaged: its checksum is not the one in the release. Nothing was changed; try again."
    fi
    say "Checksum is right"
}

# ── Who can open the page ─────────────────────────────────────────────────────

# Leaves the address to listen on in $address, and the password, if any, in $password.
choose_access() {
    if [ -z "$lan" ]; then
        lan=no
        if [ "$interactive" = yes ]; then
            say ""
            say "The web page can start sorts and look through folders."
            if confirm "Let other computers and phones on your network open it, with a password?" no; then lan=yes; fi
        fi
    fi

    address=127.0.0.1
    password=
    [ "$lan" = yes ] || return 0

    address=0.0.0.0
    password=${OABO_PASSWORD:-}
    if [ -z "$password" ]; then
        password=$(head -c 1024 /dev/urandom | LC_ALL=C tr -dc 'A-Za-z0-9' | cut -c 1-20)
        [ "${#password}" -eq 20 ] || die "Could not make up a password. Set one in OABO_PASSWORD."
    fi
    # These mean the same in every file the password is written to, without any quoting.
    case $password in
        *[!A-Za-z0-9._~@%+=:,-]*) usage_error "Use only letters, digits and . _ ~ @ % + = : , - in OABO_PASSWORD." ;;
    esac
    [ "${#password}" -ge 8 ] || usage_error "OABO_PASSWORD has to have at least 8 characters."
}

# $1 where the password is kept
say_address() {
    say ""
    say "Open http://127.0.0.1:$port on this computer."
    if [ -n "$password" ]; then
        say "From others on your network: http://<this computer's name or address>:$port"
        say "User name: admin"
        if [ -n "${OABO_PASSWORD:-}" ]; then
            say "Password:  the one you set in OABO_PASSWORD"
        else
            say "Password:  $password"
        fi
        say "(It is kept in $1.)"
    fi
}

# ── Server edition, in the home folder ────────────────────────────────────────

find_platform() {
    system=$(uname -s)
    case $system in
        Linux) rid=linux ;;
        Darwin) rid=osx ;;
        *) die "There is no version for $system. On Windows, use install.ps1 or the setup: $releases" ;;
    esac
    case $(uname -m) in
        x86_64 | amd64) rid=$rid-x64 ;;
        aarch64 | arm64) rid=$rid-arm64 ;;
        *) die "There is no version for a $(uname -m) processor, only for 64-bit Intel, AMD and ARM." ;;
    esac
    # Terminal itself may be running as an Intel program on Apple silicon.
    if [ "$rid" = osx-x64 ] && [ "$(sysctl -n sysctl.proc_translated 2> /dev/null || true)" = 1 ]; then
        rid=osx-arm64
    fi
    if [ "$system" = Linux ] && [ -e /etc/alpine-release ]; then
        die "The program needs glibc, which Alpine does not have. Use --docker here."
    fi
}

home_paths() {
    case ${HOME:-} in
        /*[!/]*) ;;
        *) die "HOME is not set to your home folder." ;;
    esac
    lib=$HOME/.local/lib/book-organizer
    link=$HOME/.local/bin/book-organizer
    data=$HOME/.local/share/book-organizer
    config=$HOME/.config/book-organizer
    unit=$HOME/.config/systemd/user/book-organizer.service
    agent=$HOME/Library/LaunchAgents/$label.plist

    # Where "systemctl --user" finds the systemd of this user. sudo and cron leave it out, and "su" may
    # leave the one of somebody else.
    runtime=/run/user/$(id -u)
    if [ -d "$runtime" ] && [ ! -w "${XDG_RUNTIME_DIR:-/run/user/nobody}" ]; then
        export XDG_RUNTIME_DIR="$runtime"
    fi
}

# The version of the program in $1, or nothing.
version_of() {
    [ -x "$1" ] || return 0
    "$1" version 2> /dev/null | LC_ALL=C grep -Eo '[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z][0-9A-Za-z.-]*)?' | head -n 1
}

# Whether version $1 is of a later release than $2, going by their three numbers.
is_later() {
    printf '%s\n%s\n' "${1%%-*}" "${2%%-*}" | awk -F . '
        NR == 1 { a = $1; b = $2; c = $3 }
        NR == 2 { exit !(a > $1 || a == $1 && (b > $2 || b == $2 && c > $3)) }'
}

has_service() { [ -f "$unit" ] || [ -f "$agent" ]; }

write_config() {
    mkdir -p "$config"
    # Before there is anything in it: it is where a password goes.
    (umask 077 && : > "$config/server.env")
    password_line="#OABO_PASSWORD=choose-a-long-one"
    [ -z "$password" ] || password_line="OABO_PASSWORD=$password"
    cat > "$config/server.env" << CONFIG
# Settings for the Book Organizer's background service, one NAME=value a line. Everything else is
# chosen on the web page. After a change, restart it:
#   $restart_command

# 127.0.0.1 lets only this computer open the page. Use 0.0.0.0 for your whole network, and a password.
ASPNETCORE_URLS=http://$address:$port
$password_line
CONFIG
}

write_unit() {
    mkdir -p "$(dirname "$unit")"
    cat > "$unit" << 'UNIT'
[Unit]
Description=OpenAudible Book Organizer
Documentation=https://github.com/orbitalteapot/OpenAudible-BookOrganizer

[Service]
EnvironmentFile=-%h/.config/book-organizer/server.env
ExecStart=%h/.local/lib/book-organizer/book-organizer serve --data %h/.local/share/book-organizer
Restart=on-failure
RestartSec=5
RestartPreventExitStatus=2
TimeoutStopSec=30
NoNewPrivileges=yes

[Install]
WantedBy=default.target
UNIT
}

write_agent() {
    mkdir -p "$(dirname "$agent")"
    # $HOME is filled in when it starts, so whatever is in the name of the folder needs no escaping here.
    cat > "$agent" << 'AGENT'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>Label</key>
    <string>com.openaudible.bookorganizer.server</string>
    <key>ProgramArguments</key>
    <array>
        <string>/bin/sh</string>
        <string>-c</string>
        <string>set -a; . "$HOME/.config/book-organizer/server.env"; exec "$HOME/.local/lib/book-organizer/book-organizer" serve --data "$HOME/.local/share/book-organizer"</string>
    </array>
    <key>RunAtLoad</key>
    <true/>
    <key>KeepAlive</key>
    <dict>
        <key>SuccessfulExit</key>
        <false/>
    </dict>
</dict>
</plist>
AGENT
}

# Whether nothing answers at $port. Given a few seconds, as a program told to stop can take that long.
port_is_free() {
    tries=0
    while :; do
        outcome=0
        curl --silent --noproxy '*' --max-time 5 --output /dev/null "http://127.0.0.1:$port/" || outcome=$?
        # What curl says when nobody accepts the connection. Any other failure is of something that did.
        if [ "$outcome" = 7 ]; then return 0; fi
        tries=$((tries + 1))
        if [ "$tries" -ge "$1" ]; then return 1; fi
        sleep 1
    done
}

# The port in the settings file handed in, or the usual one.
read_port() {
    port=$(sed -n 's/^ASPNETCORE_URLS=[^ ]*:\([0-9][0-9]*\)\/*$/\1/p' | tail -n 1)
    port=${port:-5123}
}

# Puts the agent in $agent to work in place of the one that may be running. "bootout" can be done before
# the program is, and until then "bootstrap" fails.
load_agent() {
    domain=gui/$(id -u)
    tries=0
    until launchctl bootstrap "$domain" "$agent" 2> /dev/null; do
        tries=$((tries + 1))
        if [ "$tries" -ge 40 ]; then
            die "It is installed, but macOS did not start it in the background. Try: launchctl bootstrap $domain \"$agent\""
        fi
        sleep 1
    done
}

can_run_service() {
    if [ "$system" = Darwin ]; then return 0; fi
    have systemctl && systemctl --user show-environment > /dev/null 2>&1
}

# $1 the program, $2 where to look when it does not answer
wait_for_answer() {
    attempt=0
    until "$1" health --url "http://127.0.0.1:$port" > /dev/null 2>&1; do
        attempt=$((attempt + 1))
        if [ "$attempt" -ge 30 ]; then
            die "It is installed, but does not answer at http://127.0.0.1:$port. To see why: $2"
        fi
        sleep 1
    done
}

# Sets up the background service, or restarts the one there is with the new program.
set_up_service() {
    if [ "$system" = Darwin ]; then
        restart_command="launchctl kickstart -k gui/$(id -u)/$label"
    else
        restart_command="systemctl --user restart book-organizer"
    fi

    if [ -f "$config/server.env" ]; then
        if [ -n "$port_given$lan" ]; then
            warn "Kept the address and password there are. To change them, edit $config/server.env"
        fi
        password=
        read_port < "$config/server.env"
        change_port="Set another one in $config/server.env, then run this again."
    else
        choose_access
        change_port="Choose another one: --service --port $((port + 1))"
    fi

    # The one there is makes room first. What answers after that is something else: without this check
    # it would be taken for the new service, which could not start.
    if [ "$system" = Darwin ]; then
        launchctl bootout "gui/$(id -u)/$label" 2> /dev/null || true
    else
        systemctl --user stop book-organizer.service 2> /dev/null || true
    fi
    port_is_free 30 ||
        die "It is installed, but not running in the background: something else already answers at http://127.0.0.1:$port, perhaps another Book Organizer. $change_port"

    [ -f "$config/server.env" ] || write_config
    mkdir -p "$data"
    if [ "$system" = Darwin ]; then
        write_agent
        load_agent
    else
        write_unit
        systemctl --user daemon-reload
        systemctl --user enable --quiet book-organizer.service
        systemctl --user restart book-organizer.service
    fi

    if [ "$system" = Darwin ]; then see="Console, or $restart_command"; else see="journalctl --user -u book-organizer, or, if that finds no journal files, sudo journalctl _SYSTEMD_USER_UNIT=book-organizer.service"; fi
    wait_for_answer "$lib/book-organizer" "$see"

    say_address "$config/server.env"
    if [ "$system" = Linux ] && [ ! -e "/var/lib/systemd/linger/$(id -un)" ]; then
        say ""
        say "It runs while you are signed in. To keep it running without that, and start it with the computer:"
        say "  sudo loginctl enable-linger $(id -un)"
    fi
}

install_in_home() {
    if [ "$(id -u)" = 0 ]; then
        die "Run this as yourself rather than as root. For the whole computer there is --system, which needs a system with .deb or .rpm packages, and otherwise --docker."
    fi
    if [ -e "$link" ] || [ -L "$link" ]; then
        [ "$(readlink "$link" || true)" = "$lib/book-organizer" ] ||
            die "$link is there already and is not ours. Move it away first."
    fi

    old_version=$(version_of "$lib/book-organizer")
    fetch "-$rid.tar.gz"

    if [ "$old_version" != "$new_version" ]; then
        put_in_place
    elif [ -z "$service" ] && { [ ! -e "$lib/$unfinished" ] || ! has_service; }; then
        # Leaves the service alone, which may be in the middle of a sort.
        say "Version $new_version is already installed. Nothing to do."
        return 0
    fi

    if [ -z "$service" ]; then
        service=no
        if has_service; then
            service=yes
        elif [ "$interactive" = yes ] && [ -z "$old_version" ] && can_run_service; then
            say ""
            if confirm "Keep it running in the background, starting when you sign in?" yes; then service=yes; fi
        fi
    fi

    if [ "$service" = yes ] && has_service && [ "$system" = Linux ] && [ ! -d "$runtime" ]; then
        # Nobody is signed in, as in a cron job at night, so the service does not run either.
        say "The background service starts with it when you sign in."
    elif [ "$service" = yes ]; then
        can_run_service || ! has_service ||
            die "It is installed, but the background service there is cannot be reached, and may still run the version before it. Sign in as $(id -un) and run this again, or restart the computer."
        can_run_service || die "It is installed, but there is no systemd for your user here to run it in the background. Start it with: book-organizer serve --data \"$data\""
        set_up_service
    else
        if [ -n "$port_given$lan" ]; then
            warn "--port and --lan are for the background service, which is not set up. See: book-organizer help serve"
        fi
        say ""
        say "Start it with:  book-organizer serve --data \"$data\""
        say "then open http://127.0.0.1:5123. \"book-organizer help\" lists the other commands."
    fi
    # With --no-service, the one there is may still run the version before it.
    if [ "$service" = yes ] || ! has_service; then rm -f -- "$lib/$unfinished"; fi

    case ":$PATH:" in
        *":$HOME/.local/bin:"*) ;;
        *)
            say ""
            say "$HOME/.local/bin is not on your PATH. Add it in your shell's settings, or type $link"
            ;;
    esac
}

# Whether the program in $1 works on this computer. "version" may be answered without the ICU library,
# which most other things need, so it is also asked whether anything answers on a port nothing uses. It
# says no with 1; what breaks off ends with more than 125.
try_program() {
    "$1" version || return 1
    outcome=0
    "$1" health --url http://127.0.0.1:1 || outcome=$?
    [ "$outcome" -le 125 ]
}

# Unpacks $package beside the program and swaps the two once the new one has been seen to run.
put_in_place() {
    mkdir -p "$(dirname "$lib")" "$(dirname "$link")"
    staging=$(mktemp -d "$HOME/.local/lib/.book-organizer.XXXXXX")
    # -o: the files are ours, whoever packed them.
    tar -xzof "$package" -C "$staging"
    unpacked=$staging/book-organizer-$new_version-$rid

    if ! output=$(try_program "$unpacked/book-organizer" 2>&1); then
        case $output in
            *ICU*) die "The program needs the ICU library. Install it (libicu on Fedora, libicu-dev on Debian and Ubuntu), then run this again. Nothing was changed." ;;
        esac
        printf '%s\n' "$output" >&2
        die "The program does not run on this computer. Nothing was changed. The Docker version may: --docker"
    fi

    if [ -e "$lib" ]; then
        [ -f "$lib/book-organizer" ] || die "$lib is there already and is not ours. Move it away first."
        mv -- "$lib" "$staging/old"
    fi
    # Until the service runs the new version as well.
    : > "$unpacked/$unfinished"
    if ! mv -- "$unpacked" "$lib"; then
        [ ! -e "$staging/old" ] || mv -- "$staging/old" "$lib"
        die "Could not write to $lib. The version that was there is back."
    fi
    ln -sfn "$lib/book-organizer" "$link"

    if [ -n "$old_version" ]; then
        say "Updated from $old_version to $new_version"
    else
        say "Installed version $new_version in $lib"
    fi
}

# ── Server edition, for the whole computer ────────────────────────────────────

# What takes care of packages here: "deb", "rpm", "pkg" or nothing.
package_kind() {
    if [ "$(uname -s)" = Darwin ]; then
        echo pkg
    elif have dpkg && have apt-get; then
        echo deb
    elif have rpm && [ -n "$(rpm_tool)" ]; then
        echo rpm
    fi
}

system_package_installed() {
    case $(package_kind) in
        deb) dpkg-query -W -f '${db:Status-Status}' book-organizer 2> /dev/null | grep -qx installed ;;
        rpm) rpm -q book-organizer > /dev/null 2>&1 ;;
        pkg) [ -f /usr/local/lib/book-organizer/uninstall.sh ] ;;
        *) return 1 ;;
    esac
}

# Not zypper: openSUSE has other names for what the package needs.
rpm_tool() { for tool in dnf yum; do if have "$tool"; then echo "$tool"; return; fi; done; }

install_package() {
    say "Installing it for the whole computer, which needs root."
    if [ "$kind" = pkg ]; then
        as_root installer -pkg "$package" -target /
        if [ -f "$agent" ]; then launchctl kickstart -k "gui/$(id -u)/$label" || true; fi
    elif [ "$kind" = deb ]; then
        # An older version only when it was asked for by number.
        # Settings somebody changed stay as they are, without a question nobody is there to answer.
        as_root apt-get install --yes ${version:+--allow-downgrades} \
            -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold "$package"
    else
        as_root "$(rpm_tool)" install --assumeyes "$package"
    fi
}

install_for_system() {
    kind=$(package_kind)
    [ -n "$kind" ] || die "--system needs a Linux with .deb or .rpm packages. Leave it out to install in your home folder, or use --docker."
    if [ -n "$port_given$lan" ]; then
        usage_error "--port and --lan do not go with --system. Set the address and a password in /etc/book-organizer/server.env afterwards."
    fi

    if [ -n "$run_as" ]; then
        case $run_as in
            root | -* | *[!A-Za-z0-9._-]*) usage_error "--run-as needs the name of an ordinary user." ;;
        esac
        id -u "$run_as" > /dev/null 2>&1 || usage_error "There is no user \"$run_as\"."
    fi

    if [ "$kind" = pkg ]; then
        [ -z "$run_as$service" ] || usage_error "--run-as, --service and --no-service do not go with the .pkg."
        old_version=$(version_of /usr/local/bin/book-organizer)
        fetch "-macos-${rid#osx-}.pkg"
    else
        old_version=$(version_of /usr/bin/book-organizer)
        fetch "-$rid.$kind"
    fi
    if [ -z "$package" ]; then
        say "Version $new_version is already installed."
    else
        install_package
    fi

    if [ "$kind" = pkg ]; then
        say "How to run it in the background: /usr/local/lib/book-organizer/README.txt"
    fi
    [ -d /run/systemd/system ] || return 0

    me=${SUDO_USER:-$(id -un)}
    drop_in=/etc/systemd/system/book-organizer.service.d/user.conf
    if [ -z "$service" ]; then
        service=no
        if [ "$interactive" = yes ] && ! systemctl is-enabled --quiet book-organizer; then
            say ""
            if confirm "Start it now and with the computer?" yes; then service=yes; fi
        fi
    fi
    if [ "$service" = yes ] && [ "$interactive" = yes ] && [ -z "$run_as" ] && [ "$me" != root ] && [ ! -e "$drop_in" ]; then
        if confirm "Run it as you ($me)? Otherwise it has a user of its own, which you have to let into your folders." yes; then
            run_as=$me
        fi
    fi

    if [ -n "$run_as" ]; then
        make_work_folder
        printf '[Service]\nUser=%s\nGroup=%s\n' "$run_as" "$(id -g "$run_as")" > "$work/user.conf"
        as_root install -D -m 644 "$work/user.conf" "$drop_in"
        as_root systemctl daemon-reload
        as_root systemctl try-restart book-organizer
    fi
    if [ "$service" = yes ]; then
        # Only root can read it, as it is where a password goes. That one is not shown.
        as_root cat /etc/book-organizer/server.env > "$work/server.env" || die "Could not read /etc/book-organizer/server.env."
        read_port < "$work/server.env"
        if ! systemctl is-active --quiet book-organizer && ! port_is_free 5; then
            die "It is installed, but not started: something else already answers at http://127.0.0.1:$port, perhaps another Book Organizer. Set another port in /etc/book-organizer/server.env, then run: sudo systemctl enable --now book-organizer"
        fi
        as_root systemctl enable --now book-organizer
        wait_for_answer /usr/bin/book-organizer "journalctl -u book-organizer"
        password=
        say_address /etc/book-organizer/server.env
        if grep -q '^OABO_PASSWORD=.' "$work/server.env"; then
            say "User name: admin. The password is the one in /etc/book-organizer/server.env."
        fi
    fi
}

# ── Docker ────────────────────────────────────────────────────────────────────

compose() {
    if docker compose version > /dev/null 2>&1; then
        docker compose "$@"
    else
        docker-compose "$@"
    fi
}

check_docker() {
    have docker || die "Docker is not installed. See https://docs.docker.com/engine/install/, or use --server instead."
    docker compose version > /dev/null 2>&1 || have docker-compose ||
        die "Docker is here, but Docker Compose is not. See https://docs.docker.com/compose/install/"
    docker info > /dev/null 2>&1 ||
        die "Docker does not answer. Is it running, and may you use it? If it needs root here, run this with sudo: curl -fsSL $installer | sudo sh -s -- --docker"
}

# Leaves the full path of the folder $1 in $folder. $2 says which one, for the message.
resolve_folder() {
    case $1 in
        # Typed at a question, where no shell has filled it in.
        [~]) folder=$HOME ;;
        [~]/*) folder=$HOME/${1#??} ;;
        *) folder=$1 ;;
    esac
    if [ ! -d "$folder" ]; then
        problem="The $2 folder $1 does not exist. Create it first, or check that its drive is connected."
        return 1
    fi
    folder=$(CDPATH='' cd -- "$folder" && pwd) || {
        problem="The $2 folder $1 cannot be opened."
        return 1
    }
    case $folder in
        /) problem="The $2 folder cannot be the whole disk."; return 1 ;;
        *[[:cntrl:]]*) problem="The name of the $2 folder has a character that cannot be written to docker-compose.yml."; return 1 ;;
    esac
}

# $1 question, $2 which folder, $3 what the options gave. Leaves the path in $folder.
choose_folder() {
    if [ -n "$3" ]; then
        resolve_folder "$3" "$2" || die "$problem"
    elif [ "$interactive" = no ]; then
        usage_error "--docker needs --$2 when it cannot ask."
    else
        while :; do
            ask "$1"
            [ -n "$reply" ] || continue
            if resolve_folder "$reply" "$2"; then break; fi
            say "$problem" > /dev/tty
        done
    fi
}

# A value for docker-compose.yml: in single quotes nothing has a meaning but the quote itself, and
# Compose takes $$ for a dollar sign.
yaml() { printf '%s' "$1" | sed "s/'/''/g; s/\\\$/\$\$/g; s/^/'/; s/\$/'/"; }

# The folder a container is set up in unless --dir says otherwise: in the home folder of whoever is at
# the computer, also when they needed sudo for Docker. Root's own is closed to them.
default_folder() {
    owner_home=
    if [ "$(id -u)" = 0 ] && [ -n "${SUDO_USER:-}" ] && ! is_ours "$HOME/book-organizer/docker-compose.yml"; then
        owner_home=$(getent passwd "$SUDO_USER" 2> /dev/null || grep "^$SUDO_USER:" /etc/passwd 2> /dev/null || true)
        owner_home=$(printf '%s\n' "$owner_home" | head -n 1 | cut -d : -f 6)
        [ -d "$owner_home" ] || owner_home=
    fi
    printf '%s\n' "${owner_home:-$HOME}/book-organizer"
}

# Only a file written here: somebody's own may start other containers as well.
is_ours() { [ -f "$1" ] && [ "$(head -n 1 "$1")" = "$compose_marker" ]; }

install_docker() {
    check_docker
    dir=${dir:-$(default_folder)}
    file=$dir/docker-compose.yml

    if [ -e "$file" ]; then
        is_ours "$file" ||
            die "$file is there already, and was not written by this script. To update what it starts, run \"docker compose pull\" and \"docker compose up -d\" there. To set up another, choose a folder with --dir."
        if [ -n "$source_folder$destination_folder$export_file$puid$pgid$port_given$lan" ]; then
            die "$file is there already. Change it there, then run: docker compose up -d. To write a new one, move it away first."
        fi
        if [ -n "$version" ]; then
            # Written back into the file rather than over it, so that it stays whose it is.
            changed=$(sed "s|^\( *image: $image:\)[^ ]*|\1$version|" "$file")
            printf '%s\n' "$changed" > "$file"
        fi
        tag=$(sed -n "s|^ *image: $image:\([^ ]*\).*|\1|p" "$file" | head -n 1)
        say "Updating the container set up in $dir"
        (cd -- "$dir" && compose pull && compose up -d) || die "Docker could not update it. See the messages above."
        wait_for_container
        if is_version "$tag"; then
            say "It runs version $tag, and stays with it until told otherwise. To follow new releases again, change \"$tag\" in $file to \"latest\" and run this again."
        else
            say "Up to date."
        fi
        return 0
    fi

    say "Setting up a container. Books are copied: nothing in OpenAudible's own folder is changed."
    choose_folder "Folder OpenAudible saves its books in:" source "$source_folder"
    source_folder=$folder
    choose_folder "Folder of the library to sort into (it must exist):" destination "$destination_folder"
    destination_folder=$folder
    # Where they lead, as either can be reached through a link. The container sees two folders that have nothing to
    # do with each other, so the program cannot tell there.
    real_source=$(CDPATH='' cd -- "$source_folder" && pwd -P)
    real_destination=$(CDPATH='' cd -- "$destination_folder" && pwd -P)
    case $real_destination/ in
        "$real_source"/*) die "The library cannot be OpenAudible's folder or a folder inside it. Choose another one." ;;
    esac

    if [ -z "$export_file" ] && [ "$interactive" = yes ]; then
        say "The list of books is exported in OpenAudible, as CSV or JSON."
        while :; do
            ask "That file (leave empty to put it in $dir/data as books.csv later):"
            export_file=$reply
            [ -n "$export_file" ] || break
            if resolve_export; then break; fi
            say "$problem" > /dev/tty
        done
    elif [ -n "$export_file" ]; then
        resolve_export || die "$problem"
    fi

    choose_owner
    choose_access
    write_compose

    if [ "$start" = yes ]; then
        say "Starting it"
        (cd -- "$dir" && compose up -d) || die "Docker could not start it. $file is written; once the problem is solved, run \"docker compose up -d\" there. If an older Book Organizer still runs in Docker, stop it first: run \"docker compose down\" in its folder."
        wait_for_container
    else
        say "Wrote $file. Start it with: cd \"$dir\" && docker compose up -d"
    fi
    say_address "$dir/.env"
    [ -n "$export_file" ] || say "Put your export from OpenAudible in $dir/data as books.csv."
    say "Its files are in $dir. Run this again to update."
}

# The folder is shared with the container rather than the file, which OpenAudible replaces each time:
# Docker would hold on to the old one.
resolve_export() {
    export_name=${export_file##*/}
    case $export_file in
        */*) export_folder=${export_file%/*} ;;
        *) export_folder=. ;;
    esac
    resolve_folder "${export_folder:-/}" export || return 1
    case $export_name in
        *[[:cntrl:]]*) problem="That file name cannot be written to docker-compose.yml."; return 1 ;;
    esac
    if [ ! -f "$folder/$export_name" ]; then
        problem="There is no file $export_file."
        return 1
    fi
    export_folder=$folder
}

# Who the sorted books belong to: the person running this, whoever called sudo, or otherwise whoever
# the library belongs to now.
choose_owner() {
    if [ -z "$puid" ]; then
        puid=$(id -u)
        pgid=${pgid:-$(id -g)}
        if [ "$puid" = 0 ] && is_number "${SUDO_UID:-}" && is_number "${SUDO_GID:-}"; then
            puid=$SUDO_UID
            pgid=$SUDO_GID
        elif [ "$puid" = 0 ]; then
            # shellcheck disable=SC2012 # "stat" takes other options on every system; the ids come first.
            owner=$(ls -ldn -- "$destination_folder" | awk 'NR == 1 { print $3 ":" $4 }')
            puid=${owner%:*}
            pgid=${owner#*:}
        fi
    fi
    pgid=${pgid:-$puid}
    say "Sorted books will belong to user $puid, group $pgid."
}

# The name of this computer's time zone, such as Europe/Oslo, or nothing when it cannot be told.
find_time_zone() {
    zone=$(readlink /etc/localtime 2> /dev/null || true)
    case $zone in
        */zoneinfo/*) zone=${zone##*/zoneinfo/} ;;
        *) zone=$(head -n 1 /etc/timezone 2> /dev/null || true) ;;
    esac
    printf '%s\n' "$zone" | LC_ALL=C grep -Ex '[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+)*' || true
}

write_compose() {
    time_zone=$(find_time_zone)
    mkdir -p "$dir/data"
    dir=$(CDPATH='' cd -- "$dir" && pwd)
    file=$dir/docker-compose.yml

    if [ -n "$password" ]; then
        (umask 077 && : > "$dir/.env.new")
        printf 'OABO_PASSWORD=%s\n' "$password" > "$dir/.env.new"
        mv -- "$dir/.env.new" "$dir/.env"
    fi

    new_file=$dir/.docker-compose.yml.new
    {
        cat << COMPOSE
$compose_marker
# After a change, run "docker compose up -d" in this folder. Everything that can be set here:
# $readme
services:
  book-organizer-web:
    image: $image:${version:-latest}
    container_name: openaudible-bookorganizer
    restart: unless-stopped
    ports:
COMPOSE
        if [ "$address" = 127.0.0.1 ]; then
            say "      # Only this computer can open the page. Without \"127.0.0.1:\" your whole network can: set a"
            say "      # password first, by adding OABO_PASSWORD below."
            say "      - \"127.0.0.1:$port:5123\""
        else
            say "      - \"$port:5123\""
        fi
        cat << COMPOSE
    environment:
      # Who the sorted books belong to.
      PUID: "$puid"
      PGID: "$pgid"
      # The clock that "every day at 03:00" goes by.
      TZ: ${time_zone:-UTC}
      SOURCE_PATH: /source
      DESTINATION_PATH: /destination
COMPOSE
        if [ -n "$export_file" ]; then
            say "      CSV_PATH: $(yaml "/export/$export_name")"
        else
            say "      CSV_PATH: /data/books.csv"
        fi
        if [ -n "$password" ]; then
            say "      # The user name is \"admin\". The password is in the file .env beside this one."
            # shellcheck disable=SC2016 # Compose fills this in, not the shell.
            say '      OABO_PASSWORD: ${OABO_PASSWORD:?is not set in .env}'
        fi
        cat << COMPOSE
    volumes:
      # The settings and the history of earlier sorts.
      - ./data:/data
      # OpenAudible's folder, which is only ever read.
      - type: bind
        source: $(yaml "$source_folder")
        target: /source
        read_only: true
        bind:
          create_host_path: false
COMPOSE
        # Only OpenAudible's own name for it: a folder "images" beside the books may be anything.
        art_folder=${source_folder%/*}/art
        if [ -d "$art_folder" ]; then
            cat << COMPOSE
      # The cover pictures. The organizer looks for them in a folder "art" beside the one with the books.
      - type: bind
        source: $(yaml "$art_folder")
        target: /art
        read_only: true
        bind:
          create_host_path: false
COMPOSE
        fi
        cat << COMPOSE
      # The library. A missing folder is an error rather than an empty new one, so that an unplugged
      # drive is noticed.
      - type: bind
        source: $(yaml "$destination_folder")
        target: /destination
        bind:
          create_host_path: false
COMPOSE
        if [ -n "$export_file" ]; then
            cat << COMPOSE
      # The folder with the export.
      - type: bind
        source: $(yaml "$export_folder")
        target: /export
        read_only: true
        bind:
          create_host_path: false
COMPOSE
        fi
    } > "$new_file"

    (cd -- "$dir" && compose --file "$new_file" config --quiet) || {
        rm -f -- "$new_file"
        die "Docker Compose does not accept these settings. Nothing was started."
    }
    mv -- "$new_file" "$file"

    # Made with sudo, the folder still belongs to whoever has to put the export in it.
    if [ "$(id -u)" = 0 ] && is_number "${SUDO_UID:-}" && is_number "${SUDO_GID:-}"; then
        for made in "$dir" "$dir/data" "$file" "$dir/.env"; do
            [ ! -e "$made" ] || chown "$SUDO_UID:$SUDO_GID" "$made"
        done
    fi
}

wait_for_container() {
    attempt=0
    while :; do
        state=$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' openaudible-bookorganizer 2> /dev/null || true)
        case $state in
            healthy | running) return 0 ;;
        esac
        attempt=$((attempt + 1))
        # Docker before version 25 looks for the first time after a whole minute, so ask it ourselves.
        if [ $((attempt % 10)) = 0 ] && docker exec openaudible-bookorganizer dotnet /app/ManagerApi.dll health > /dev/null 2>&1; then
            return 0
        fi
        if [ "$attempt" = 5 ]; then say "Waiting for it to answer"; fi
        if [ "$attempt" -ge 90 ]; then
            die "The container was started but does not answer. To see why: docker logs openaudible-bookorganizer"
        fi
        sleep 1
    done
}

# ── Removing ──────────────────────────────────────────────────────────────────

# The files the organizer writes, by name: whatever else is in the folder is not ours to delete.
delete_settings() {
    rm -f -- "$1"/settings.json* "$1"/history.json*
    rmdir -- "$1" 2> /dev/null || true
}

# Leaves what is installed here, of what $edition allows, in $found: "home", "system" and "docker".
find_installed() {
    home_paths
    found=
    if [ "$edition" != docker ] && [ -e "$lib" ]; then found="$found home"; fi
    if [ "$edition" != docker ] && system_package_installed; then found="$found system"; fi
    if [ "$edition" != server ] && is_ours "${dir:-$(default_folder)}/docker-compose.yml"; then found="$found docker"; fi
}

delete_home_settings() {
    delete_settings "$data"
    rm -f -- "$config/server.env"
    rmdir -- "$config" 2> /dev/null || true
}

delete_system_settings() {
    # The .deb has done most of this. The patterns are for root's shell: nobody else can list the folder.
    as_root sh -c 'rm -f /var/lib/book-organizer/settings.json* /var/lib/book-organizer/history.json* \
        /etc/book-organizer/server.env* /etc/systemd/system/book-organizer.service.d/user.conf
        rmdir /var/lib/book-organizer /etc/book-organizer /etc/systemd/system/book-organizer.service.d 2> /dev/null || true'
}

# Leaves in $left what --delete-settings finds of a server edition that was removed without it: "home" and "system".
# Docker needs no such thing: its docker-compose.yml stays with the settings, and it is found by that.
find_left_settings() {
    left=
    if [ "$edition" = docker ] || [ -n "$dir" ]; then return 0; fi
    for file in "$data"/settings.json* "$data"/history.json* "$config/server.env"; do
        if [ -e "$file" ]; then left=home; fi
    done
    if [ -d /var/lib/book-organizer ] || [ -d /etc/book-organizer ]; then left="$left system"; fi
}

uninstall() {
    system=$(uname -s)
    find_installed
    case $found in
        '')
            if [ "$delete_settings" = yes ]; then find_left_settings; else left=; fi
            [ -n "$left" ] || die "Nothing to remove was found${dir:+ in $dir}."
            case $left in *home*) delete_home_settings ;; esac
            case $left in
                *system*)
                    # dpkg still knows a removed .deb. With only its files deleted, the next installation
                    # would leave out server.env, as one the administrator does not want.
                    if [ "$(package_kind)" = deb ] &&
                        dpkg-query -W -f '${db:Status-Status}' book-organizer 2> /dev/null | grep -qx config-files; then
                        as_root dpkg --purge book-organizer
                    fi
                    delete_system_settings
                    ;;
            esac
            say "Deleted the settings and the history."
            ;;
        *home*docker | *system*docker) usage_error "Both the server and the Docker version are here. Add --server or --docker to say which one." ;;
    esac

    case $found in *home*) uninstall_from_home ;; esac
    case $found in *system*) uninstall_from_system ;; esac
    case $found in *docker*) uninstall_docker ;; esac
    say "Your audiobooks were not touched."
}

uninstall_from_home() {
    unreached=
    if [ -f "$unit" ]; then
        if can_run_service; then
            systemctl --user disable --now book-organizer.service || true
        elif [ -d "$runtime" ]; then
            unreached=yes
        fi
        rm -f -- "$unit" "$(dirname "$unit")/default.target.wants/book-organizer.service"
        if can_run_service; then systemctl --user daemon-reload || true; fi
    fi
    if [ -f "$agent" ]; then
        launchctl bootout "gui/$(id -u)/$label" 2> /dev/null || true
        rm -f -- "$agent"
    fi

    if [ "$(readlink "$link" 2> /dev/null || true)" = "$lib/book-organizer" ]; then rm -f -- "$link"; fi
    if [ -f "$lib/book-organizer" ]; then rm -rf -- "$lib"; fi
    say "Removed the program."
    if [ -n "$unreached" ]; then
        warn "The background service could not be reached to stop it. If the web page still opens, restart the computer."
    fi

    if [ "$delete_settings" = yes ]; then
        delete_home_settings
        say "Deleted the settings and the history."
    else
        kept=
        for folder in "$data" "$config"; do
            if [ -d "$folder" ]; then kept="${kept:+$kept and }$folder"; fi
        done
        if [ -n "$kept" ]; then say "Settings and history are still in $kept."; fi
    fi
}

uninstall_from_system() {
    say "Removing it from the whole computer, which needs root."
    if [ "$(package_kind)" = pkg ]; then
        as_root /usr/local/lib/book-organizer/uninstall.sh
        rm -f -- "$agent"
        if [ "$delete_settings" = yes ]; then delete_settings "$data"; fi
        return 0
    elif [ "$(package_kind)" = deb ]; then
        action=remove
        if [ "$delete_settings" = yes ]; then action=purge; fi
        as_root apt-get "$action" --yes book-organizer
    else
        as_root "$(rpm_tool)" remove --assumeyes book-organizer
    fi

    if [ "$delete_settings" = yes ]; then
        delete_system_settings
        say "Deleted the settings and the history."
    else
        say "Settings and history are still in /var/lib/book-organizer and /etc/book-organizer."
    fi
}

uninstall_docker() {
    check_docker
    dir=${dir:-$(default_folder)}
    (cd -- "$dir" && compose down) || die "Docker could not remove the container. See the messages above."
    say "Removed the container."

    if [ "$delete_settings" = yes ]; then
        # The container may have written them as another user.
        rm -f -- "$dir"/data/settings.json* "$dir"/data/history.json* ||
            die "Could not delete the settings in $dir/data. Delete that folder yourself, if need be with sudo."
        rmdir -- "$dir/data" 2> /dev/null || true
        rm -f -- "$dir/docker-compose.yml" "$dir/.env"
        rmdir -- "$dir" 2> /dev/null || true
        say "Deleted the settings and the history."
    else
        say "Settings, history and docker-compose.yml are still in $dir."
    fi
}

# ── Start ─────────────────────────────────────────────────────────────────────

main() {
    edition='' version='' yes=no
    port='' port_given='' lan='' service='' scope='' run_as=''
    source_folder='' destination_folder='' export_file='' dir='' puid='' pgid='' start=yes
    action=install delete_settings=no

    while [ $# -gt 0 ]; do
        option=$1
        case $option in
            # These take a value, as the next argument or after "=".
            --version | --port | --run-as | --source | --destination | --export | --dir | --puid | --pgid)
                [ $# -ge 2 ] || usage_error "$option needs a value."
                value=$2
                shift
                ;;
            --*=*)
                value=${option#*=}
                option=${option%%=*}
                ;;
        esac

        case $option in
            --version) version=$value ;;
            --port) port=$value ;;
            --run-as) run_as=$value scope=system ;;
            --source) source_folder=$value ;;
            --destination) destination_folder=$value ;;
            --export) export_file=$value ;;
            --dir) dir=$value ;;
            --puid) puid=$value ;;
            --pgid) pgid=$value ;;
            "$1") # No "=" in it.
                case $option in
                    --server) edition=${edition:-server} ;;
                    --docker) edition=${edition:-docker} ;;
                    --yes | -y) yes=yes ;;
                    --lan) lan=yes ;;
                    --service) service=yes ;;
                    --no-service) service=no ;;
                    --system) scope=system ;;
                    --no-start) start=no ;;
                    --uninstall) action=uninstall ;;
                    --delete-settings) delete_settings=yes ;;
                    --help | -h) usage; return 0 ;;
                    *) usage_error "Unknown option $1." ;;
                esac
                [ "$option" != --server ] || [ "$edition" = server ] || usage_error "Choose --server or --docker, not both."
                [ "$option" != --docker ] || [ "$edition" = docker ] || usage_error "Choose --server or --docker, not both."
                ;;
            *) usage_error "Unknown option $option." ;;
        esac
        shift
    done

    [ -z "$version" ] || is_version "$version" || usage_error "\"$version\" is not a version. Use one like 4.0.0."
    [ -z "$puid" ] || is_number "$puid" || usage_error "--puid needs a number. \"id -u\" prints yours."
    [ -z "$pgid" ] || is_number "$pgid" || usage_error "--pgid needs a number. \"id -g\" prints yours."
    port_given=$port
    port=${port:-5123}
    if ! is_number "$port" || [ "$port" -lt 1 ] || [ "$port" -gt 65535 ]; then
        usage_error "--port needs a number from 1 to 65535."
    fi
    [ "$delete_settings" = no ] || [ "$action" = uninstall ] || usage_error "--delete-settings only goes with --uninstall."

    interactive=no
    if [ "$yes" = no ] && [ -t 1 ] && (: < /dev/tty) 2> /dev/null; then interactive=yes; fi

    trap cleanup EXIT
    trap 'exit 130' INT
    trap 'exit 143' TERM

    if [ "$action" = uninstall ]; then
        uninstall
        return 0
    fi

    if [ -z "$edition" ]; then
        if [ -n "$source_folder$destination_folder$export_file$dir$puid$pgid" ]; then
            edition=docker
        elif [ "$scope" = system ] || [ -n "$service" ]; then
            edition=server
        fi
    fi
    # Run again without saying which, it updates the one that is there.
    if [ -z "$edition" ]; then
        find_installed
        case $found in
            '' | *home*docker | *system*docker) ;;
            *docker) edition=docker ;;
            *) edition=server ;;
        esac
    fi
    if [ -z "$edition" ]; then
        if [ "$interactive" = yes ]; then
            say "OpenAudible Book Organizer"
            say ""
            say "  1  Server: the program itself, without Docker"
            say "  2  Docker: the same in a container, for a NAS or home server that has Docker"
            say ""
            while :; do
                ask "Which one?" 1
                case $reply in
                    1) edition=server; break ;;
                    2) edition=docker; break ;;
                esac
            done
        else
            usage_error "Say which one to install: --server or --docker."
        fi
    fi

    home_paths
    if [ "$edition" = docker ]; then
        install_docker
        return 0
    fi

    if [ -n "$source_folder$destination_folder$export_file$dir$puid$pgid" ]; then
        usage_error "The folder and user options go with --docker. With --server, choose the folders on the web page."
    fi
    choose_releases
    find_platform
    if [ -z "$scope" ] && [ ! -e "$lib" ]; then
        # The package that is there gets updated, and root gets a package where there are any.
        if system_package_installed || { [ "$(id -u)" = 0 ] && [ -n "$(package_kind)" ]; }; then scope=system; fi
    fi
    if [ "$scope" = system ]; then install_for_system; else install_in_home; fi
}

# The braces make this one command: cut short anywhere, it is an error instead of a different command.
{ main "$@"; }

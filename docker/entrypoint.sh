#!/bin/sh
# Starts the Book Organizer in the container, as the user the sorted books should belong to.
#
# Installed as "book-organizer" on the PATH as well as being the image's entry point, so
#   docker exec <container> book-organizer sort
# files its books as the same user as the server does, instead of as root.
#
#   PUID, PGID  Run as this user and group (numbers; `id` on the host prints yours). PGID defaults to
#               PUID. Needs the container to start as root, which it does unless --user is given.
#   UMASK       Octal, such as 002 to let the group change the sorted books. 022 when unset.
set -eu

fail() {
    echo "book-organizer: $1" >&2
    exit 2
}

warn() {
    echo "book-organizer: $1" >&2
}

# Ten digits hold every id Linux has; anything longer would wrap around to some other user.
check_id() {
    case $2 in
        *[!0-9]*) fail "$1=\"$2\" is not a number. Use a numeric id, such as 1000 (run \`id\` on the host to see yours)." ;;
        ???????????*) fail "$1=\"$2\" is too large to be a user or group id." ;;
    esac
}

# Set but empty counts as unset: that is what Compose passes for a variable missing from .env.
puid=${PUID:-}
pgid=${PGID:-}
umask_value=${UMASK:-}

check_id PUID "$puid"
check_id PGID "$pgid"
if [ -z "$puid" ] && [ -n "$pgid" ]; then
    fail "PGID is set but PUID is not. Set both, or only PUID."
fi
pgid=${pgid:-$puid}

# Always set, as "docker exec" can hand on Docker's own umask of 000: everybody could then change the books.
umask 022
if [ -n "$umask_value" ]; then
    case $umask_value in
        *[!0-7]* | ?????*) fail "UMASK=\"$umask_value\" is not a umask. Use three octal digits, such as 022 or 002." ;;
    esac
    umask "$umask_value"
fi

# root's home folder cannot be read by anyone else, and there is nothing in it. "/" is also what
# Docker itself sets for a --user that the image does not know.
export HOME=/

set -- dotnet /app/ManagerApi.dll "$@"

# Read as the program reads its paths: the spaces around one are not part of it.
trim() {
    printf %s "$1" | sed 's/^[[:space:]]*//; s/[[:space:]]*$//'
}

settings=$(trim "${OABO_SETTINGS_PATH:-}")
settings=${settings:-/data/settings.json}
settings_folder=$(realpath -m "$(dirname "$settings")")
existing=$settings_folder
while [ ! -e "$existing" ]; do
    existing=$(dirname "$existing")
done

# Whether $1 is on something mapped into the container, rather than in the container itself.
is_mapped() {
    folder=$1
    while [ "$folder" != / ]; do
        if mountpoint -q "$folder"; then
            return 0
        fi
        folder=$(dirname "$folder")
    done
    return 1
}

settings_mapped=true
if ! is_mapped "$existing"; then
    settings_mapped=false
    warn "Nothing is mapped to $settings_folder, so choices made on the page will not be kept. Check the volume mapping for OABO_SETTINGS_PATH."
fi

if [ -z "$puid" ]; then
    exec "$@"
fi

if [ "$(id -u)" != 0 ]; then
    if [ "$(id -u):$(id -g)" != "$puid:$pgid" ]; then
        warn "PUID and PGID are ignored: the container was started with --user (or \"user:\") and already runs as $(id -u):$(id -g)."
    fi
    exec "$@"
fi

# Groups given with --group-add are kept, since they are how a container is let into a shared
# folder. root's own group is not one of them.
groups=
for group in $(id -G); do
    [ "$group" = 0 ] || groups="${groups:+$groups,}$group"
done
if [ -n "$groups" ]; then
    groups="--groups=$groups"
else
    groups=--clear-groups
fi

# Tried before anything is changed, and because exec would leave only setpriv's own error behind.
if ! setpriv --reuid="$puid" --regid="$pgid" "$groups" true 2> /dev/null; then
    fail "Could not switch to user $puid:$pgid. The container needs the SETUID and SETGID capabilities for PUID and PGID; without them, use --user $puid:$pgid instead."
fi

# Lets that user save the settings. Docker makes a missing ./data folder on the host as root, and an
# earlier run without PUID left its files owned by root. Only the folder itself and the files the
# organizer writes there: never the export beside them, and never anything in the library, which may
# be shared and is far too large to walk at every start. -h, so a link changes and not its target.
for path in /data "$settings" "$settings.lock" "$settings.watched" "$(dirname "$settings")/history.json"; do
    if [ -e "$path" ] && [ "$(stat -c %u:%g "$path")" != "$puid:$pgid" ]; then
        chown -h "$puid:$pgid" "$path" 2> /dev/null ||
            warn "Could not make $puid:$pgid the owner of $path, so settings may not be saved."
    fi
done

can_write() {
    setpriv --reuid="$puid" --regid="$pgid" "$groups" test -w "$1"
}

# Whether $1 is the source, the library or a folder in one of them. By name too, for one that is missing now.
# shellcheck disable=SC3013 # The image's shell has -ef.
in_library() {
    source=$(trim "${SOURCE_PATH:-}")
    destination=$(trim "${DESTINATION_PATH:-}")
    folder=$1
    while [ "$folder" != / ]; do
        for library in "${source:-/}" "${destination:-/}"; do
            if [ "$folder" -ef "$library" ] || [ "$folder" = "$(realpath -m "$library")" ]; then
                return 0
            fi
        done
        folder=$(dirname "$folder")
    done
    return 1
}

# Whether the settings folder is as Docker makes one, with nothing in it but what the organizer keeps there.
# Any other may be somebody's own, or hold a library that was chosen on the page and is not known here.
# shellcheck disable=SC3013
is_dockers_own() {
    [ "$(stat -c %u:%g "$existing")" = 0:0 ] &&
        [ ! "$settings_folder" -ef "$(dirname "$(trim "${CSV_PATH:-/}")")" ] &&
        ! in_library "$settings_folder" &&
        [ -z "$(find "$settings_folder" -mindepth 1 -maxdepth 1 \
            ! -name "$(basename "$settings")*" ! -name 'history.json*' ! -name lost+found 2> /dev/null)" ]
}

# OABO_SETTINGS_PATH can name a folder other than /data, which Docker makes as root just the same.
if [ "$settings_folder" != /data ] && [ "$settings_mapped" = true ] && ! can_write "$existing"; then
    if is_dockers_own; then
        # Not with UMASK, which could keep that user out of the folders on the way.
        (umask 022 && mkdir -p "$settings_folder" && chown "$puid:$pgid" "$settings_folder") 2> /dev/null || true
    fi
    can_write "$settings_folder" ||
        warn "$puid:$pgid cannot write in $settings_folder, so settings will not be saved. Let that user write there, on the host."
fi

exec setpriv --reuid="$puid" --regid="$pgid" "$groups" --no-new-privs "$@"

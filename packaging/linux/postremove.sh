#!/bin/sh
# Runs after the .deb or .rpm is removed or updated, as root.
#   deb: "remove", "purge", or one of several for an update
#   rpm: 0 for a removal, 1 for an update
set -eu

case ${1:-} in
    remove | 0 | purge)
        if [ -d /run/systemd/system ]; then
            systemctl daemon-reload || true
        fi
        ;;
esac

# Only when asked for by name ("apt purge"), and only the files the organizer writes itself: somebody
# may have put a library in this folder. The user stays, so that its id is never given to another
# one along with the books it owns.
if [ "${1:-}" = purge ]; then
    rm -f /var/lib/book-organizer/settings.json* /var/lib/book-organizer/history.json*
    rmdir /var/lib/book-organizer 2> /dev/null || true
    rmdir /etc/book-organizer 2> /dev/null || true
fi

#!/bin/sh
# Runs after the .deb or .rpm is installed or updated, as root.
#   deb: "configure", then the version that was there before, if any
#   rpm: 1 for a first installation, 2 for an update
set -eu

if ! getent passwd book-organizer > /dev/null; then
    useradd --system --user-group --no-create-home --home-dir /var/lib/book-organizer \
        --shell /usr/sbin/nologin --comment "OpenAudible Book Organizer" book-organizer
fi

case ${1:-} in
    configure) previous=${2:-} ;;
    1) previous= ;;
    *) previous=yes ;;
esac

# There is no systemd to talk to in a container, or while an image is being put together.
if [ -d /run/systemd/system ]; then
    systemctl daemon-reload || true
    # Only when it was already running. A sort this interrupts carries on with the next one.
    if [ -n "$previous" ]; then
        systemctl try-restart book-organizer.service || true
    fi
fi

if [ -z "$previous" ]; then
    cat << 'NEXT'

The Book Organizer is installed but not started. To start it, now and with the computer:
    sudo systemctl enable --now book-organizer
Then open http://127.0.0.1:5123 on this computer.

It runs as a user of its own, which has to be let into your audiobook folders. How, and how to open
the page from other computers: /usr/share/doc/book-organizer/README

NEXT
fi

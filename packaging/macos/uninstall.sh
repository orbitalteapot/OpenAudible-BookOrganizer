#!/bin/sh
# Removes what the server edition's .pkg installed: the program, and nothing else. Settings, the
# history of earlier sorts and the audiobooks stay where they are.
set -eu

if [ "$(id -u)" != 0 ]; then
    echo "Run this with sudo: sudo $0" >&2
    exit 1
fi

# The service belongs to the person who started it, not to root.
if [ -n "${SUDO_UID:-}" ]; then
    launchctl bootout "gui/$SUDO_UID/com.openaudible.bookorganizer.server" 2> /dev/null || true
fi

rm -f /usr/local/bin/book-organizer
rm -rf /usr/local/lib/book-organizer
pkgutil --forget com.openaudible.bookorganizer.server > /dev/null || true

echo "Removed. If it was started when you sign in, also delete"
echo "  ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist"
echo "Settings and history are still in ~/.local/share/book-organizer."

#!/bin/sh
# Runs before the .deb or .rpm is removed or updated, as root.
#   deb: "remove", or "upgrade" and the new version
#   rpm: 0 for a removal, 1 for an update
set -eu

case ${1:-} in
    remove | 0)
        if [ -d /run/systemd/system ]; then
            systemctl disable --now book-organizer.service || true
        fi
        ;;
esac

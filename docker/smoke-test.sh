#!/usr/bin/env bash
# Checks a built image the way people run it: as a server, as a one-off command, as somebody other
# than root, and locked down.
#
# Usage: docker/smoke-test.sh <image>
# Needs docker, curl and jq. Everything it makes is removed again.
set -euo pipefail

image=${1:?Usage: docker/smoke-test.sh <image>}
owner=1234:2345
container=book-organizer-smoke-test-$$
work=$(mktemp -d)

cleanup() {
    status=$?
    if [ "$status" != 0 ]; then
        echo "--- container log"
        docker logs "$container" 2>&1 || true
    fi
    docker rm --force --volumes "$container" > /dev/null 2>&1 || true
    # The files belong to the users the containers ran as, so a container has to remove them.
    docker run --rm --entrypoint rm --volume "$work:/work" "$image" -rf \
        /work/data /work/source /work/destination /work/locked-down || true
    rm -rf "$work"
}
trap cleanup EXIT

check() {
    echo "ok: $1"
}

die() {
    echo "FAILED: $1" >&2
    exit 1
}

expect() {
    [ "$2" = "$3" ] || die "$1: expected \"$3\", got \"$2\""
    check "$1"
}

mkdir "$work/data" "$work/source" "$work/destination" "$work/locked-down"
# As Docker leaves a folder it had to create itself.
docker run --rm --entrypoint chown --volume "$work:/work" "$image" 0:0 /work/data
docker run --rm --entrypoint chown --volume "$work:/work" "$image" "$owner" /work/destination
docker run --rm --entrypoint chown --volume "$work:/work" "$image" 5555:5555 /work/locked-down

printf 'audio' > "$work/source/B001.m4b"
printf 'Title,Author,Series Name,Series Sequence,File name\nFirst Study,Ann Author,Studies,1,B001\n' > "$work/books.csv"
chmod 755 "$work"
chmod 644 "$work/books.csv" "$work/source/B001.m4b"

paths=(
    --env CSV_PATH=/books.csv --env SOURCE_PATH=/source --env DESTINATION_PATH=/destination
    --volume "$work/books.csv:/books.csv:ro" --volume "$work/source:/source:ro"
)
sorted="Ann Author/Studies/Book 1/First Study.m4b"

# ── One-off commands ──────────────────────────────────────────────────────────
docker run --rm "$image" version
check "\"version\" runs"

status=0
docker run --rm "${paths[@]}" "$image" sort --new-library || status=$?
expect "a library that is not mounted is not made up inside the container" "$status" 3

status=0
docker run --rm --env PUID=me "$image" version 2> /dev/null || status=$?
expect "a PUID that is not a number is refused" "$status" 2

status=0
docker run --rm --env PUID="${owner%:*}" --env PGID="${owner#*:}" "${paths[@]}" \
    --volume "$work/destination:/destination" "$image" sort || status=$?
expect "a folder no sort has used needs --new-library" "$status" 3

result=$(docker run --rm --env PUID="${owner%:*}" --env PGID="${owner#*:}" --env UMASK=027 "${paths[@]}" \
    --volume "$work/destination:/destination" "$image" sort --new-library --json)
expect "a one-off sort copies the book" "$(jq .counts.new <<< "$result")" 1
expect "the sorted book belongs to PUID:PGID, with UMASK applied" \
    "$(docker run --rm --entrypoint stat --volume "$work/destination:/destination" "$image" -c '%u:%g %a' "/destination/$sorted")" "$owner 640"

result=$(docker run --rm --user 5555:5555 --read-only --cap-drop ALL "${paths[@]}" \
    --volume "$work/locked-down:/destination" "$image" sort --new-library --json)
expect "it sorts with --user, --read-only and no capabilities" "$(jq .counts.new <<< "$result")" 1
expect "the source is untouched" "$(cat "$work/source/B001.m4b")" audio

# ── The server ────────────────────────────────────────────────────────────────
docker run --detach --name "$container" --env PUID="${owner%:*}" --env PGID="${owner#*:}" "${paths[@]}" \
    --read-only --cap-drop ALL --cap-add CHOWN --cap-add SETUID --cap-add SETGID \
    --volume "$work/data:/data" --volume "$work/destination:/destination" \
    --publish 127.0.0.1::5123 "$image" > /dev/null
url=http://$(docker port "$container" 5123/tcp)

for _ in $(seq 60); do
    health=$(docker inspect --format '{{.State.Health.Status}}' "$container")
    [ "$health" = starting ] || break
    sleep 1
done
expect "the health check passes" "$health" healthy
expect "the server answers from outside" "$(curl -fsS "$url/api/health" | jq -r .status)" ok
curl -fsS "$url/" | grep -q '<div id="root"' || die "the web page is not served"
check "the web page is served"
expect "it knows it is a container" "$(curl -fsS "$url/api/update" | jq -r .edition)" docker

curl -fsS -X PUT -H 'Content-Type: application/json' -d '{"copySpeed":"gentle"}' "$url/api/settings" > /dev/null
expect "the settings are saved by PUID:PGID in a folder Docker made as root" \
    "$(docker exec "$container" stat -c %u:%g /data/settings.json)" "$owner"

# `docker exec` starts as root whatever PUID says; a second book shows whose files it makes.
printf 'more audio' > "$work/source/B002.m4b"
printf 'Second Study,Ann Author,Studies,2,B002\n' >> "$work/books.csv"
result=$(docker exec "$container" book-organizer sort --json)
expect "\"docker exec\" sorts beside the running server" "$(jq -c '[.counts.new, .counts.upToDate]' <<< "$result")" "[1,1]"
expect "its files belong to PUID:PGID too" \
    "$(docker exec --user "$owner" "$container" stat -c %u:%g "/destination/Ann Author/Studies/Book 2/Second Study.m4b")" "$owner"

started=$SECONDS
docker stop --timeout 20 "$container" > /dev/null
[ $((SECONDS - started)) -lt 10 ] || die "the server does not stop when asked to"
check "the server stops when asked to"
expect "it stops cleanly" "$(docker inspect --format '{{.State.ExitCode}}' "$container")" 0

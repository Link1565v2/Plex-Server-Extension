#!/bin/sh
# Runs StormKeeper as the user Plex runs as, so it can read Plex's files: PUID and PGID, or else whoever owns Plex's settings.
set -e
data="${STORMKEEPER_DATA:-/stormkeeper}"
if [ "$1" = setup ] || [ "$(id -u)" != 0 ]; then exec /app/StormKeeper "$@"; fi
owner=
for d in "$PLEX_DATA" "/config/Library/Application Support/Plex Media Server" "/config/Plex Media Server" "/var/lib/plexmediaserver/Library/Application Support/Plex Media Server"; do
    if [ -n "$d" ] && [ -f "$d/Preferences.xml" ]; then owner=$(stat -c '%u %g' "$d/Preferences.xml"); break; fi
done
uid="${PUID:-${owner% *}}"; gid="${PGID:-${owner#* }}"
uid="${uid:-1000}"; gid="${gid:-1000}"
case "$uid$gid" in *[!0-9]*) echo "PUID and PGID have to be numbers"; exit 1;; esac
mkdir -p "$data"
[ "$(stat -c '%u:%g' "$data")" = "$uid:$gid" ] || chown -R "$uid:$gid" "$data"
# (a new, empty folder that Docker or the setup made as root; one with anything in it is left as it is)
if [ -d /backups ] && [ "$(stat -c %u /backups)" = 0 ] && [ -z "$(ls -A /backups 2>/dev/null)" ]; then chown "$uid:$gid" /backups 2>/dev/null || true; fi
[ "$uid" = 0 ] && exec /app/StormKeeper "$@"
exec setpriv --reuid "$uid" --regid "$gid" --clear-groups /app/StormKeeper "$@"

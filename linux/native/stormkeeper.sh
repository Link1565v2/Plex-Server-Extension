#!/bin/sh
# The stormkeeper command: what's done on the server itself rather than on StormKeeper's page.
# (what's deleted is always written out in full, never put together from a variable)
set -u
conf=/etc/stormkeeper.conf home=/opt/stormkeeper data=/var/lib/stormkeeper

fail() { echo "$*" >&2; exit 1; }
root() { [ "$(id -u)" = 0 ] || fail "Run that with sudo: sudo stormkeeper $1"; }
setting() { sed -n "s/^$1=\"\\(.*\\)\"\$/\\1/p" "$conf" 2>/dev/null | tail -n 1; }

# as_user <user> <group> <command...>: as the service will run it, with the other groups that user is in
as_user() {
    u=$1 g=$2; shift 2
    if id "$u" >/dev/null 2>&1; then setpriv --reuid "$u" --regid "$g" --init-groups "$@"; else setpriv --reuid "$u" --regid "$g" --clear-groups "$@"; fi
}

# Makes a folder StormKeeper can write to. One that has things in it is never given a new owner.
prepare() {
    user=$1 group=$2 folder=$3 plex=$4 made=
    case "$folder" in /*) ;; *) fail "Give the folder's full path, such as /mnt/backups/plex." ;; esac
    folder=$(readlink -m -- "$folder")
    case "$folder/" in
        / | // | /bin/* | /boot/* | /dev/* | /etc/* | /lib/* | /lib64/* | /proc/* | /sbin/* | /sys/* | /usr/* | /tmp/* | /var/tmp/*) fail "$folder is one of the system's own folders, or is emptied by it. Choose another." ;;
        "$data"/* | "$home"/*) fail "$folder is StormKeeper's own. Choose another." ;;
        "$plex"/*) fail "The backups can't go inside Plex's own data folder. Choose another." ;;
    esac
    if [ ! -e "$folder" ]; then
        (umask 022; mkdir -p -- "$(dirname -- "$folder")") && mkdir -m 750 -- "$folder" || fail "$folder couldn't be made."
        made=1
    fi
    [ -d "$folder" ] || fail "$folder isn't a folder."
    if as_user "$user" "$group" sh -c '[ -w "$1" ] && [ -x "$1" ] && [ -r "$1" ]' - "$folder"; then echo "StormKeeper can use $folder."; return 0; fi
    if [ -n "$(ls -A -- "$folder")" ]; then
        fail "$folder has things in it, and $user (who StormKeeper runs as) isn't allowed to write there. Choose a new folder inside it, such as $folder/stormkeeper."
    fi
    if ! chown "$user:$group" -- "$folder" 2>/dev/null; then
        [ -z "$made" ] || rmdir -- "$folder"
        fail "$folder couldn't be given to $user. For a network share or a Windows disk, who may write there is set where it's mounted."
    fi
    chmod u+rwx -- "$folder"
    if ! as_user "$user" "$group" sh -c '[ -w "$1" ] && [ -x "$1" ]' - "$folder"; then
        [ -z "$made" ] || rmdir -- "$folder"
        fail "$user (who StormKeeper runs as) still can't write to $folder: one of the folders above it is closed to others. Choose somewhere else, outside a person's home folder."
    fi
    echo "StormKeeper can use $folder."
}

code() { journalctl -q --no-pager -o cat -u stormkeeper "_SYSTEMD_INVOCATION_ID=$(systemctl show -p InvocationID --value stormkeeper)" 2>/dev/null | sed -n 's/.*enter the code:  \([A-Z0-9-]*\).*/\1/p' | tail -n 1; }

main() {
    case "${1:-}" in
        status) exec systemctl --no-pager status stormkeeper ;;
        log) exec journalctl --no-pager -n 200 -u stormkeeper ;;
        restart) root restart; systemctl restart stormkeeper ;;
        code)
            root code
            if [ -s "$data/sign-in.json" ]; then echo "A password has been chosen already. Forgotten it? sudo stormkeeper reset-password"; return 0; fi
            c=$(code); [ -n "$c" ] || fail "There's no code. Is StormKeeper running? See: stormkeeper status"
            echo "$c" ;;
        reset-password)
            root reset-password
            rm -f -- /var/lib/stormkeeper/sign-in.json && systemctl restart stormkeeper || fail "StormKeeper couldn't be started again. See: stormkeeper status"
            c=; n=0
            while [ -z "$c" ] && [ $n -lt 20 ]; do sleep 1; n=$((n + 1)); c=$(code); done
            echo "The password is gone. Open StormKeeper's page and choose a new one, with the code ${c:-from: sudo stormkeeper code}" ;;
        folder)
            root "folder <path>"; [ $# = 2 ] || fail "Which folder? sudo stormkeeper folder /mnt/backups/plex"
            prepare "$(setting STORMKEEPER_USER)" "$(setting STORMKEEPER_GROUP)" "$2" "$(setting PLEX_DATA)" && echo "Now choose it in StormKeeper's Settings." ;;
        prepare) root prepare; prepare "$2" "$3" "$4" "$5" ;;              # (the installer's)
        uninstall)
            root uninstall
            all=; [ "${2:-}" != --settings-too ] || all=1
            echo "This takes StormKeeper off this server. Plex and your backups are left as they are."
            if [ -n "$all" ]; then echo "Its settings and password go too."; else echo "Its settings are kept, for if you install it again (--settings-too takes them away as well)."; fi
            printf 'Uninstall it? [y/N] '; read -r yes || yes=
            case "$yes" in [yY]*) ;; *) echo "Nothing was changed."; return 0 ;; esac
            systemctl disable --now stormkeeper >/dev/null 2>&1
            rm -f -- /etc/systemd/system/stormkeeper.service; rm -rf -- /opt/stormkeeper; systemctl daemon-reload
            [ -z "$all" ] || rm -rf -- /etc/stormkeeper.conf /var/lib/stormkeeper
            rm -f -- /usr/local/bin/stormkeeper
            echo "StormKeeper is gone." ;;
        *) cat <<'END'
StormKeeper's page does most things. On the server itself:
  stormkeeper status                 whether it's running
  stormkeeper log                    what it's been doing
  sudo stormkeeper code              the code for choosing the first password
  sudo stormkeeper reset-password    choose a new password
  sudo stormkeeper folder <path>     make a folder it can keep backups in
  sudo stormkeeper restart
  sudo stormkeeper uninstall         backups are always left alone
END
        ;;
    esac
}
main "$@"; exit $?

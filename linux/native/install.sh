#!/bin/sh
# Installs StormKeeper as a service beside a Plex Media Server that's installed on this machine, or updates it.
#   sudo sh install.sh            asks what it needs to
#   sudo sh install.sh --help     what can be said beforehand
# Everything's looked at and tried first. Plex itself is never changed, stopped or restarted.
# (what's deleted is always written out in full, never put together from a variable)
set -u
here=$(cd -- "$(dirname -- "$0")" && pwd) || exit 1
conf=/etc/stormkeeper.conf home=/opt/stormkeeper unit=/etc/systemd/system/stormkeeper.service tool=/usr/local/bin/stormkeeper
library="Plug-in Support/Databases/com.plexapp.plugins.library.db"

fail() { echo; echo "$*" >&2; exit 1; }
help() {
    cat <<'END'
sudo sh install.sh [options]
  --backups <folder>      where backups go at first (it can be changed in Settings)
  --port <number>         the port of StormKeeper's page: 8770 unless you say
  --this-computer-only    only a browser on this machine can open the page
  --whole-network         any browser on your network can (it has a password)
  --plex-data <folder>    Plex's data folder, if it isn't found by itself
  --plex-url <address>    where Plex answers: http://127.0.0.1:32400 unless you say
  --ffmpeg                install FFmpeg too, which Stereo Sound needs (with apt)
  --yes                   don't ask anything
To take it off again: sudo stormkeeper uninstall
END
}

backups= port= listen=unsaid plex= url= yes= ffmpeg=
while [ $# -gt 0 ]; do
    case "$1" in
        --backups | --port | --plex-data | --plex-url)
            [ $# -ge 2 ] || fail "$1 needs something after it."
            case "$1" in --backups) backups=$2 ;; --port) port=$2 ;; --plex-data) plex=$2 ;; *) url=$2 ;; esac
            shift ;;
        --this-computer-only) listen=127.0.0.1 ;;
        --whole-network) listen= ;;
        --ffmpeg) ffmpeg=1 ;;
        --yes) yes=1 ;;
        --help | -h) help; exit 0 ;;
        *) help; fail "There's no option $1." ;;
    esac
    shift
done
[ -t 0 ] || yes=1

# ---- can it be here at all?
[ "$(id -u)" = 0 ] || fail "This needs to be run with sudo: sudo sh install.sh"
[ -d /run/systemd/system ] || fail "This machine doesn't use systemd, which StormKeeper's service needs. If Plex is in Docker, use StormKeeper's Docker version."
for need in systemctl setpriv readlink sed stat; do command -v $need >/dev/null 2>&1 || fail "This needs the command $need, which isn't on this machine."; done
case "$(uname -m)" in x86_64) is=x64 ;; aarch64) is=arm64 ;; *) is=$(uname -m) ;; esac
[ "$(cat "$here/built-for" 2>/dev/null)" = "$is" ] || fail "This download is for $(cat "$here/built-for" 2>/dev/null || echo "another kind of") processors, and this machine is $is."

saved() { sed -n "s/^$1=\"\\(.*\\)\"\$/\\1/p" "$conf" 2>/dev/null | tail -n 1; }
# ask <question> <otherwise>: the answer is in $said
ask() {
    said=$2
    [ -z "$yes" ] || return 0
    printf '%s [%s] ' "$1" "$2"; read -r said || said=
    [ -n "$said" ] || said=$2
}

# ---- Plex's data folder
has() { [ -n "$1" ] && [ -f "$1/$library" ]; }
of() { tr '\0' '\n' <"$1/environ" 2>/dev/null | sed -n "s/^$2=//p" | head -n 1; }
from_running() {
    # (one in a container is seen from here too, but its folders are its own)
    for p in /proc/[0-9]*; do
        [ "$(cat "$p/comm" 2>/dev/null)" = "Plex Media Serv" ] || continue
        [ "$(readlink "$p/ns/pid")" = "$(readlink /proc/1/ns/pid)" ] || continue
        d=$(of "$p" PLEX_MEDIA_SERVER_APPLICATION_SUPPORT_DIR)
        [ -n "$d" ] || d="$(of "$p" HOME)/Library/Application Support"
        if has "$d/Plex Media Server"; then echo "$d/Plex Media Server"; return; fi
    done
}
if [ -n "$plex" ]; then
    has "$plex" || plex="$plex/Plex Media Server"
    has "$plex" || fail "Plex's library isn't in there. The folder to give has \"Preferences.xml\" and \"Plug-in Support\" in it."
else
    plex=$(from_running)
    for d in "$(saved PLEX_DATA)" "/var/lib/plexmediaserver/Library/Application Support/Plex Media Server" "/var/snap/plexmediaserver/common/Library/Application Support/Plex Media Server"; do
        [ -n "$plex" ] || ! has "$d" || plex=$d
    done
    if [ -z "$plex" ]; then
        echo "Plex's data folder wasn't found. If Plex is in Docker, StormKeeper's Docker version finds it by itself."
        [ -z "$yes" ] || fail "Say where it is with --plex-data."
        printf 'Where is it? (the folder with Preferences.xml in it) '; read -r said || said=
        has "$said" || fail "Plex's library isn't in there, so nothing was changed."
        plex=$said
    fi
fi
plex=$(readlink -f -- "$plex")
[ -f "$plex/Preferences.xml" ] || fail "Plex's settings, Preferences.xml, aren't in $plex."
user=$(stat -c %U -- "$plex/Preferences.xml") group=$(stat -c %G -- "$plex/Preferences.xml")
[ "$user" != UNKNOWN ] || user=$(stat -c %u -- "$plex/Preferences.xml")
[ "$group" != UNKNOWN ] || group=$(stat -c %g -- "$plex/Preferences.xml")

chmod 755 -- "$here/bin/StormKeeper"
version=$("$here/bin/StormKeeper" version 2>&1) || fail "StormKeeper can't run on this machine: $version
It needs glibc (so not Alpine), libstdc++ and OpenSSL. If this folder is on a disk that programs can't be run from, move it first."
old=; [ ! -x /opt/stormkeeper/bin/StormKeeper ] || old=$(/opt/stormkeeper/bin/StormKeeper version 2>/dev/null) || old="an older one"

echo
echo "StormKeeper $version${old:+ (installed now: $old)}"
echo "  Plex's data:  $plex"
echo "  Runs as:      $user, the owner of Plex's settings. It can only read Plex's folder."
echo

# ---- what's the person's to choose
if [ -z "$backups" ]; then
    backups=$(saved STORMKEEPER_BACKUPS)
    # (once it's installed, the folder is chosen in Settings)
    if [ -z "$old" ] || [ -z "$backups" ]; then ask "Where should backups go? Best on a different drive from Plex's." "${backups:-/var/backups/stormkeeper}"; backups=$said; fi
fi
if [ -z "$port" ]; then port=$(saved STORMKEEPER_PORT); ask "Which port should its page be on?" "${port:-8770}"; port=$said; fi
case "$port" in "" | *[!0-9]* | ??????*) fail "The port has to be a number between 1024 and 65535." ;; esac
[ "$port" -ge 1024 ] && [ "$port" -le 65535 ] || fail "The port has to be a number between 1024 and 65535."
if [ "$listen" = unsaid ]; then
    listen=$(saved STORMKEEPER_LISTEN)
    had=y; [ -z "$listen" ] || had=n
    ask "Should other computers on your network be able to open it? It has a password. (y/n)" $had
    case "$said" in [yY]*) listen= ;; *) [ -n "$listen" ] || listen=127.0.0.1 ;; esac
fi
if [ -z "$ffmpeg" ] && [ -z "$old" ] && ! command -v ffmpeg >/dev/null 2>&1 && command -v apt-get >/dev/null 2>&1; then
    ask "Stereo Sound (clear voices for films in surround; it's off until you turn it on) needs FFmpeg, which isn't here. Install it too? (y/n)" n
    case "$said" in [yY]*) ffmpeg=1 ;; esac
fi
[ -n "$url" ] || url=$(saved PLEX_URL); [ -n "$url" ] || url=http://127.0.0.1:32400
case "$backups" in /*) ;; *) fail "Give the backup folder's full path, such as /mnt/backups/plex." ;; esac
# (these go in files with a form of their own)
for v in "$backups" "$plex" "$url"; do case "$v" in *\"* | *\\* | *\$* | *"
"*) fail "Quotes, dollar signs and backslashes can't be in a folder's name or an address here: $v" ;; esac; done
if [ "$port" != "$(saved STORMKEEPER_PORT)" ] && command -v ss >/dev/null 2>&1 && [ -n "$(ss -ltnH "sport = :$port" 2>/dev/null)" ]; then fail "Port $port is used by something else already. Choose another with --port."; fi

# ---- tried as it will run, before anything is changed
tidy() { rm -rf -- /opt/stormkeeper/new; rmdir -- /opt/stormkeeper 2>/dev/null; }
rm -rf -- /opt/stormkeeper/new
mkdir -p -- "$home" && cp -R -- "$here/bin" "$home/new" && chown -R root:root -- "$home/new" && chmod -R u=rwX,go=rX -- "$home/new" && chmod 755 -- "$home" "$home/new/StormKeeper" || { tidy; fail "StormKeeper couldn't be copied to $home."; }
backups=$(readlink -m -- "$backups")
sh "$here/stormkeeper.sh" prepare "$user" "$group" "$backups" "$plex" || { tidy; fail "Nothing was installed."; }
if [ -z "$old" ]; then
    if id "$user" >/dev/null 2>&1; then groups=--init-groups; else groups=--clear-groups; fi
    (cd / && PLEX_DATA=$plex PLEX_URL=$url setpriv --reuid "$user" --regid "$group" $groups "$home/new/StormKeeper" try "$backups") || { tidy; fail "Nothing was installed."; }
fi

# ---- and in
if [ -n "$old" ]; then
    echo "Changing over from $old…"
    systemctl stop stormkeeper
    rm -rf -- /opt/stormkeeper/undo
    mkdir -- "$home/undo" && cp -p -- "$conf" "$unit" "$tool" "$home/undo/" && mv -- "$home/bin" "$home/undo/bin" || { systemctl start stormkeeper; tidy; fail "The one that's installed couldn't be put aside, so it's been left as it was."; }
fi
back() {
    echo; echo "StormKeeper didn't start:"; journalctl -q --no-pager -o cat -n 15 -u stormkeeper
    systemctl disable --now stormkeeper >/dev/null 2>&1
    rm -rf -- /opt/stormkeeper/bin /opt/stormkeeper/new
    rm -f -- /etc/systemd/system/stormkeeper.service /usr/local/bin/stormkeeper
    if [ -n "$old" ]; then
        mv -- "$home/undo/bin" "$home/bin"; cp -p -- "$home/undo/stormkeeper.conf" "$conf"; cp -p -- "$home/undo/stormkeeper.service" "$unit"; cp -p -- "$home/undo/stormkeeper" "$tool"
        rm -rf -- /opt/stormkeeper/undo; systemctl daemon-reload; systemctl enable --now stormkeeper >/dev/null 2>&1
        fail "The one you had is back."
    fi
    rm -f -- /etc/stormkeeper.conf; rmdir -- /opt/stormkeeper 2>/dev/null; systemctl daemon-reload
    fail "It was taken off again."
}
mv -- "$home/new" "$home/bin" || back
(umask 022; cat >"$conf" <<END
# StormKeeper's settings on this server. The rest are on its page. After a change: sudo stormkeeper restart
# (Plex's folder and the user are in its service too, so for those run the installer again.)
PLEX_DATA="$plex"
PLEX_URL="$url"
STORMKEEPER_PORT="$port"
STORMKEEPER_LISTEN="$listen"
STORMKEEPER_BACKUPS="$backups"
STORMKEEPER_USER="$user"
STORMKEEPER_GROUP="$group"
END
) || back
# (a % means something to systemd, and &, | and \ to sed)
in_unit=$(printf '%s' "$plex" | sed 's/%/%%/g; s/[&|\\]/\\&/g')
(umask 022; sed "s|@USER@|$user|; s|@GROUP@|$group|; s|@PLEX@|$in_unit|" "$here/stormkeeper.service" >"$unit") || back
mkdir -p -- /usr/local/bin && cp -- "$here/stormkeeper.sh" "$tool" && chown root:root -- "$tool" && chmod 755 -- "$tool" || back
! command -v restorecon >/dev/null 2>&1 || restorecon -RF "$home" "$conf" "$unit" "$tool" >/dev/null 2>&1
systemctl daemon-reload && systemctl enable stormkeeper >/dev/null 2>&1 && systemctl restart stormkeeper || back
n=0
until STORMKEEPER_PORT=$port STORMKEEPER_LISTEN=$listen "$home/bin/StormKeeper" health; do
    n=$((n + 1)); [ $n -lt 30 ] || back
    sleep 1
done
# (something else on that port would answer too)
systemctl is-active -q stormkeeper || back
rm -rf -- /opt/stormkeeper/undo

if [ -n "$ffmpeg" ] && ! command -v ffmpeg >/dev/null 2>&1; then
    echo "Installing FFmpeg…"
    { command -v apt-get && { apt-get install -y ffmpeg || { apt-get update && apt-get install -y ffmpeg; }; }; } >/dev/null 2>&1 || echo "FFmpeg couldn't be installed, which only Stereo Sound needs. Install it yourself if you want that."
fi

at=127.0.0.1; [ -n "$listen" ] || at=$(hostname -I 2>/dev/null | cut -d' ' -f1); [ -n "$at" ] || at="<this server's address>"
echo
echo "StormKeeper $version is running, and starts with this machine."
echo "  Open it:   http://$at:$port"
if [ ! -s /var/lib/stormkeeper/sign-in.json ]; then
    c=; n=0
    while [ -z "$c" ] && [ $n -lt 10 ]; do c=$("$tool" code 2>/dev/null); n=$((n + 1)); [ -n "$c" ] || sleep 1; done
    echo "  The code:  ${c:-run  sudo stormkeeper code}   (for choosing your password)"
fi
if [ -z "$listen" ] && { command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q '^Status: active' || systemctl is-active -q firewalld; }; then
    echo "  This machine has a firewall on. To open the page from other computers, let port $port (TCP) through it."
fi
[ -n "$old" ] || echo "  Then look over Settings (where backups go, and when) and choose Save. Nothing is backed up until you do."
echo "  More:      stormkeeper"

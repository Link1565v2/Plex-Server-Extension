# StormKeeper on Linux

For Plex Media Server on Linux, installed or in Docker. It makes backups: everything, databases or playlists, on a schedule or
when asked, and clears away old ones. [Stereo Sound](#stereo-sound) gives films in surround a stereo track with clear voices.
Restoring, and stopping and starting Plex, are only on Windows so far.

> [!NOTE]
> StormKeeper is developed for Windows first, and this version has only been tested on Debian (12 and 13, x64), and in Docker Desktop on
> Windows 11 with a small library. It may well work on
> others, but nobody has checked. If anything goes wrong, please [report it](https://github.com/Link1565v2/StormKeeper-Public/issues): say which Linux and version it is, whether Plex
> is installed or in Docker, and what StormKeeper's log says (`stormkeeper log`, or `docker logs stormkeeper`). Take out anything
> private first.

- [Plex is installed on the machine](#plex-installed-on-the-machine) (the .deb or .rpm from Plex): StormKeeper is installed beside it, as a service.
- [Plex is in Docker](#plex-in-docker), on Linux or [on Windows](#docker-desktop-on-windows): StormKeeper is a container beside it.

**Use the one that matches Plex.** The Docker version is only for a Plex that's in Docker too: with a Plex that's installed, install
StormKeeper. For a Plex installed on Windows, that's [StormKeeper for Windows](../README.md#get-started).

# Plex installed on the machine

It needs systemd and glibc, so it should run on Debian, Ubuntu, Fedora and most others, but not Alpine; and an x64 or ARM64 processor. .NET is
inside. On the server:

    curl -LO https://github.com/Link1565v2/StormKeeper-Public/releases/latest/download/StormKeeper-linux-x64.tar.gz
    tar xzf StormKeeper-linux-x64.tar.gz
    sudo sh stormkeeper/install.sh

On ARM64, use `StormKeeper-linux-arm64.tar.gz` instead. Both are with the [latest release](https://github.com/Link1565v2/StormKeeper-Public/releases/latest),
and `tools\linux_package.ps1` makes them, in `dist`, if you'd rather build your own.

It finds Plex, asks where backups should go, which port to use and whether other computers may open the page, tries it all, and
only then installs. At its end it shows the page's address and the code for choosing a password. `--help` lists what can be
said beforehand instead. Plex is never changed, stopped or restarted.

- **It runs as the user who owns Plex's settings** (usually `plex`), as nobody else may read them. The service can only read
  Plex's folder: systemd keeps it from writing there.
- **Another folder for backups** is chosen in Settings, with Browse. Where StormKeeper isn't allowed to write,
  `sudo stormkeeper folder /mnt/backups/plex` makes one it can use.
- **To update,** download and unpack the new version and run its installer again. Settings, password and backups stay, and if the new one
  doesn't start, the old one is put back. Run it again too if Plex's data folder has moved.
- **Stereo Sound** needs FFmpeg, which the installer offers to install where there's `apt` (or say `--ffmpeg`), and leave to
  change the films: see [below](#stereo-sound).
- `stormkeeper` lists the rest: `status`, `log`, `code`, `reset-password`, `restart` and `uninstall`.

The page is plain HTTP: to use it from outside your own network, put it behind a reverse proxy with HTTPS. **Backups hold Plex's
sign-in**, as Plex's own folder does, so keep them where only you can read them.

Tested on Debian 12 and 13 (x64) with Plex's own .deb. Not yet on Ubuntu, ARM64, Fedora and its relatives (the .rpm, SELinux) or Plex's snap.

# Plex in Docker

Only for a Plex that's in Docker too. If Plex is installed, [install StormKeeper](#plex-installed-on-the-machine) instead.

The image is `ghcr.io/link1565v2/stormkeeper`, for x64 and ARM64, made with each release. `latest` is the newest, and each version has
its own too, such as `:1.17.0`.

## Setting it up

    docker run --rm -it -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock -v /:/host:ro ghcr.io/link1565v2/stormkeeper setup

Open `http://<the server>:8771` and enter the code it shows. It finds Plex's container, lets you choose where backups go, checks
that the folders can be read and written, asks your language and which folders of films Stereo Sound may change (none, unless
you tick some), then makes StormKeeper's container or gives you a Compose file to use instead.
Plex's own container is only looked at, never changed or restarted.

- **Docker's socket is full control of the machine.** Only this setup has it, only while it's open. StormKeeper itself never does.
- `/host` is only for Browse. Leave that part out and type the folder instead.
- With `-e STORMKEEPER_LISTEN=127.0.0.1`, StormKeeper only answers on the machine itself (behind a reverse proxy, say).

Then open StormKeeper, on port 8770 unless you chose another, and choose a password. The code it asks for is on the setup's last
step and in StormKeeper's log (`docker logs stormkeeper`). The page is plain HTTP: to use it from outside your own network, put it
behind a reverse proxy with HTTPS.

**To update,** get the new image and run the setup again. Settings, password and backups stay:

    docker pull ghcr.io/link1565v2/stormkeeper

If you used the Compose file, it's `docker compose pull`, then `docker compose up -d`.

## Docker Desktop on Windows

For a Plex that runs in Docker Desktop. **If Plex is installed on Windows itself, this isn't for you:** use
[StormKeeper for Windows](../README.md#get-started), which does more. In PowerShell:

    docker run --rm -it -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock ghcr.io/link1565v2/stormkeeper setup

Then open `http://localhost:8771` and carry on as above. What's different:

- **Backups go in a folder of Windows'**, such as `D:\Backups\Plex`. Type where it is: there's no Browse here. If the folder isn't there, it's made.
- **Plex's `/config`** can be in a Docker volume or a folder of Windows'. If StormKeeper can't tell from there whether Plex is using its
  database, it says so, and makes no backup rather than one that might not be sound.
- **Stereo Sound** works on films in folders of Windows' too.
- It runs while Docker Desktop does.

## How it's attached

StormKeeper's container borrows Plex's folders with `volumes_from`, read only, at the same places. So:

- **A folder added to Plex's container** isn't seen until StormKeeper's is made again: run the setup again. The settings, password
  and backups stay.
- **Plex's `/config` should be a folder or a named volume.** If it isn't, Plex starts afresh whenever its container is made again,
  and StormKeeper would see the old one. It notices that, and says so instead of making a backup.
- It runs as whoever owns Plex's settings. `PUID` and `PGID` say otherwise.

| Setting | What it is | Otherwise |
|---|---|---|
| `TZ` | The time zone of the schedules | UTC |
| `PLEX_URL` | Where Plex answers (it can be changed in Settings) | `http://host.docker.internal:32400` |
| `PLEX_DATA` | Plex's data folder, if it isn't in one of the usual places | found by itself |
| `STORMKEEPER_LANGUAGE` | The language Stereo Sound starts with, such as `fr-CA` or `ja` (it can be changed on its tab) | English |
| `PUID`, `PGID` | The user and group it runs as | the owner of Plex's `Preferences.xml` |

`/stormkeeper` holds its settings, and `/backups` the backups.

**Backups hold Plex's sign-in**, as Plex's own folder does, so keep them where only you can read them.

Your films can only be read too, but for the folders ticked in the setup for [Stereo Sound](#stereo-sound).

**To build the image yourself,** from the top of the repository: `docker build -f linux/Dockerfile -t stormkeeper .`, then use `stormkeeper` for the
image's name above. That needs Docker's buildx, which comes with Docker's own packages; some distributions have it as a package of its own.

**What's in it:** StormKeeper, .NET, and Ubuntu's own packages, FFmpeg among them, which is under the GNU GPL. `/licences/SOURCES.txt` in
the image says where the source of each is, in exactly the version that's there: `docker run --rm --entrypoint cat ghcr.io/link1565v2/stormkeeper /licences/SOURCES.txt`.

Forgotten the password? `docker exec stormkeeper /app/StormKeeper reset-password`, then restart the container.

# Stereo Sound

It does what it does on Windows, described in [the full guide](../docs/GUIDE.md#stereo-sound), on its own tab. It's off until you
turn it on, pick libraries, and say which folders it may change films in. Films anywhere else are never changed, and Plex's own
data can't be.

- **Your language** starts as the server's own: from `/etc/locale.conf` or `/etc/default/locale`, or for Docker, what the setup
  found there or you chose. The tab says what it found, and any other can be chosen. If the server doesn't say, it's English
  (the Docker setup goes by your browser's then).
- **Leave to change films, installed:** Plex, and so StormKeeper, often may only read them. `sudo stormkeeper media /srv/films`
  lets it write in that folder, by name (an ACL, so it needs `setfacl`): owners, and what others may do, stay as they are.
  `--undo` takes that back. A network share that can't keep such lists decides who may write where it's mounted.
- **In Docker,** tick the folders in the setup; to change which, run it again. By hand, mount the same folder at the same place
  as in Plex's container, to be written to, beside `volumes_from: ...:ro`.
- **A film's new file** keeps the old one's owner where that's allowed. Where it isn't, it belongs to StormKeeper's user, with the
  same permissions as before, and leave by name for the old owner if the group doesn't give them the same already. On a disk
  that can't keep such lists (some ZFS and NFS), a film that would need one is left alone, and the tab says so.
- **A film marked read-only** is left alone, and `stormkeeper media` doesn't change that.
- **Originals** go in `StormKeeper Originals` at the top of the folder you added (or of a disk mounted inside it). Put back, they're
  exactly as they were.
- **A film that's also elsewhere as a hard link** (a finished download still being shared, say) isn't harmed there, but the new
  file no longer shares its room on the disk.
- **FFmpeg** comes from the distribution. Fedora's own leaves some formats out; the one from RPM Fusion has them.

Tested on Debian 12 (FFmpeg 5) and 13 (FFmpeg 7), installed and in Docker, x64 only. Not yet on network shares, or with Plex's
snap or an .rpm.

# Tests

`dotnet publish linux/tests -r linux-x64 --self-contained`, then on Linux, not as root: `LinuxTests <a new, empty folder>`. It needs
FFmpeg, makes its own small films and doesn't need Plex. `files`, `languages` or `stereo` after the folder runs only those.

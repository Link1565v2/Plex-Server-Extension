# StormKeeper on Linux

For Plex Media Server on Linux, installed or in Docker. This first version makes backups: everything, databases or playlists,
on a schedule or when asked, and clears away old ones. Restoring, stopping and starting Plex, and Stereo Sound are only on
Windows so far.

- [Plex is installed on the machine](#plex-installed-on-the-machine) (the .deb or .rpm from Plex): StormKeeper is installed beside it, as a service.
- [Plex is in Docker](#plex-in-docker): StormKeeper is a container beside it.

# Plex installed on the machine

It needs systemd and glibc, so Debian, Ubuntu, Fedora and most others, but not Alpine; and an x64 or ARM64 processor. .NET is
inside. `tools\linux_package.ps1` makes the downloads, in `dist`. On the server:

    tar xzf StormKeeper-linux-x64.tar.gz
    sudo sh stormkeeper/install.sh

It finds Plex, asks where backups should go, which port to use and whether other computers may open the page, tries it all, and
only then installs. At its end it shows the page's address and the code for choosing a password. `--help` lists what can be
said beforehand instead. Plex is never changed, stopped or restarted.

- **It runs as the user who owns Plex's settings** (usually `plex`), as nobody else may read them. The service can only read
  Plex's folder: systemd keeps it from writing there.
- **Another folder for backups** is chosen in Settings, with Browse. Where StormKeeper isn't allowed to write,
  `sudo stormkeeper folder /mnt/backups/plex` makes one it can use.
- **To update,** unpack the new download and run its installer again. Settings, password and backups stay, and if the new one
  doesn't start, the old one is put back. Run it again too if Plex's data folder has moved.
- `stormkeeper` lists the rest: `status`, `log`, `code`, `reset-password`, `restart` and `uninstall`.

The page is plain HTTP: to use it from outside your own network, put it behind a reverse proxy with HTTPS. **Backups hold Plex's
sign-in**, as Plex's own folder does, so keep them where only you can read them.

Tried on Debian 12 and 13 (x64) with Plex's own .deb. Not yet on ARM64, Fedora and its relatives (the .rpm, SELinux) or Plex's snap.

# Plex in Docker

There's no ready-made image yet. From the top of the repository:

    docker build -f linux/Dockerfile -t stormkeeper .

## Setting it up

    docker run --rm -it -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock -v /:/host:ro stormkeeper setup

Open `http://<the server>:8771` and enter the code it shows. It finds Plex's container, lets you choose where backups go, checks
that the folders can be read and written, then makes StormKeeper's container or gives you a Compose file to use instead.
Plex's own container is only looked at, never changed or restarted.

- **Docker's socket is full control of the machine.** Only this setup has it, only while it's open. StormKeeper itself never does.
- `/host` is only for Browse. Leave that part out and type the folder instead.
- With `-e STORMKEEPER_LISTEN=127.0.0.1`, StormKeeper only answers on the machine itself (behind a reverse proxy, say).

Then open StormKeeper, on port 8770 unless you chose another, and choose a password. The code it asks for is on the setup's last
step and in StormKeeper's log (`docker logs stormkeeper`). The page is plain HTTP: to use it from outside your own network, put it
behind a reverse proxy with HTTPS.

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
| `PUID`, `PGID` | The user and group it runs as | the owner of Plex's `Preferences.xml` |

`/stormkeeper` holds its settings, and `/backups` the backups.

**Backups hold Plex's sign-in**, as Plex's own folder does, so keep them where only you can read them.

Forgotten the password? `docker exec stormkeeper /app/StormKeeper reset-password`, then restart the container.

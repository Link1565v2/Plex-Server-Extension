# StormKeeper on Linux

For Plex Media Server in Docker. This first version makes backups: everything, databases or playlists, on a schedule or when
asked, and clears away old ones. Restoring, stopping and starting Plex, and Stereo Sound are only on Windows so far.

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

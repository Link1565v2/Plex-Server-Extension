![StormKeeper](branding/stormkeeper-banner.png)

# StormKeeper for Plex Media Server

StormKeeper looks after Plex Media Server. It sits in the Windows tray, backs Plex up on a schedule and puts a backup back when
you need it.

**[Download the Latest Version](https://github.com/Link1565v2/StormKeeper-Public/releases/latest)** · **[Read the Full Guide](docs/GUIDE.md)**

<img src="docs/screenshots/status.png" width="560" alt="The Status tab: each kind of backup, when it last ran and when it runs next">

## What it does

- **Backs up Plex** while it keeps running: everything, just the databases (libraries, watch history and playlists), or
  playlists as files. Old backups are cleared away only after a good new one.
- **Restores** a whole backup, the databases or chosen playlists.
- **Keep Plex Running** starts Plex again if it stops. Off until you turn it on.
- **Stereo Sound** adds a stereo track with clear voices to films and episodes in surround, in the language you
  choose. Off until you turn it on.

## Which one do I need?

It goes by how Plex is running: installed with installed, Docker with Docker.

| Plex is… | Use | How |
|---|---|---|
| installed on Windows | StormKeeper for Windows | [Get started](#get-started), below |
| installed on Linux | StormKeeper for Linux | [Plex installed on the machine](linux/README.md#plex-installed-on-the-machine) |
| in Docker, on Linux | StormKeeper's Docker version | [Plex in Docker](linux/README.md#plex-in-docker) |
| in Docker, on Windows | StormKeeper's Docker version | [Docker Desktop on Windows](linux/README.md#docker-desktop-on-windows) |

**Don't mix them.** The Docker version is only for a Plex that's in Docker too, also on Windows. If Plex is installed, install StormKeeper.
Only the Windows one can restore backups and keep Plex running so far.

## Get started

This is for a Plex that's installed on Windows.

1. **Download** `StormKeeperSetup.exe` from the [latest release](https://github.com/Link1565v2/StormKeeper-Public/releases/latest).
2. **Install it** on the computer Plex runs on. The setup isn't signed with a paid certificate, so Windows may warn you about it:
   if you got it from the link above, choose "More info", then "Run anyway".
3. **Choose where backups go.** Open StormKeeper, and in **Settings** set the Backup Folder, ideally on another drive. Look over the
   schedule, then press **Save**.
4. **Make the first backup.** On the **Status** tab, press **Back Up Now** beside Databases, which is the quick one. After that,
   backups run by themselves.
5. **Turn on the extras, if you want them.**
   - Keep Plex Running: right-click the tray icon and tick it.
   - Stereo Sound: on its tab, use **Try One…** on a single film first. If you like it, tick "Do this every night" and press **Save**.

To put a backup back, pick it on the **Backups** tab and press **Restore…**.

**Keep your backup folder private:** backups include your Plex sign-in.

## What it needs

- 64-bit Windows 10 (version 1809 or later) or Windows 11, with Plex Media Server.
- Microsoft's [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0). If it's missing, the setup offers to
  download it from Microsoft (60 MB) and install it, and Windows asks for permission.
- You signed in to Windows, as that's when StormKeeper runs. A backup missed while you're away runs when you're next back.

## On Linux

There's an early version for Plex on Linux, installed or in Docker, and for Plex in Docker on Windows. It makes backups and has Stereo Sound, but can't restore, or start Plex again if it stops, yet.

> [!NOTE]
> StormKeeper is developed for Windows first, and the Linux version has only been tested on Debian, and in Docker on Windows 11. If anything goes wrong, on any
> system, please [report it](https://github.com/Link1565v2/StormKeeper-Public/issues).

- **Plex installed on the machine:** the download is with the [latest release](https://github.com/Link1565v2/StormKeeper-Public/releases/latest).
- **Plex in Docker:** there's a ready-made image, `ghcr.io/link1565v2/stormkeeper`.

[StormKeeper on Linux](linux/README.md) has the steps for both.

## Find out more

The [full guide](docs/GUIDE.md) covers everything:

- [Backups](docs/GUIDE.md#backups) and [restoring](docs/GUIDE.md#restoring)
- [Stereo Sound](docs/GUIDE.md#stereo-sound)
- [Keep Plex Running](docs/GUIDE.md#keep-plex-running)
- [Good to know](docs/GUIDE.md#good-to-know): how it all behaves, and what uninstalling leaves behind
- [Updates](docs/GUIDE.md#updates)
- [Building it yourself](docs/GUIDE.md#building)

## Licence

[GNU Affero General Public License v3.0](LICENSE). The setup also includes FFmpeg, under
[a licence of its own](docs/GUIDE.md#licence). StormKeeper isn't made by, or connected with, Plex.

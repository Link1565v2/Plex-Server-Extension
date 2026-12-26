![StormKeeper](../branding/stormkeeper-banner.png)

# StormKeeper for Plex Media Server: The Full Guide

New here? [Get started](../README.md) is the short version. For Linux, see [StormKeeper on Linux](../linux/README.md).
This guide is about the Windows version, for a Plex that's installed on Windows. If Plex is in Docker, also on Windows, use [the Docker version](../linux/README.md#plex-in-docker). Found a problem in either? Please [report it](https://github.com/Link1565v2/StormKeeper-Public/issues).

A small Windows tray app that runs beside Plex Media Server. It backs Plex up on a schedule, with no Task Scheduler or
scripts to set up, adds clear-voiced stereo sound to films and episodes, and can keep Plex running. It works with
[StormAmp](https://github.com/Link1565v2/StormAmp-Public) when that's installed too, but doesn't need it.

It was called Plex Server Extension until 1.13.0; the new setup updates that one in place. It isn't made by, or connected
with, Plex: "Plex" is Plex, Inc.'s trademark, used here only to say what the app works with.

![The Status tab: each kind of backup, when it last ran and when it runs next](screenshots/status.png)

## Backups

| Backup | What's in it | To start with |
|---|---|---|
| Everything | Plex's whole data folder and its registry settings | First Tuesday of the month, 5 am, newest 4 kept |
| Databases | Libraries, watch history, playlists (and the registry settings) | Every Sunday, 5 am, newest 8 kept |
| Playlists | Each playlist as a CSV and an M3U8 file, or just one of those | Every day, 4 am, newest 30 kept, **only without StormAmp** |

![The Backups tab: every backup in the folder, its size and how it went](screenshots/backups.png)

## Jobs

What's running now (each file being given stereo sound, how far it's got, since when) and what's waiting: a backup that's
due, the next scheduled backups and night of stereo sound, and the next files in the order they'll be done.

![The Jobs tab in dark mode: three films being given stereo sound, then the backups and films waiting](screenshots/jobs-dark.png)

## Stereo Sound

Films and episodes whose sound is surround get one more track: stereo, with the voices at full, everything else turned
down (30% to start with) and an even loudness. It's made by [FFmpeg](https://ffmpeg.org), which comes with
StormKeeper; to use another copy, choose its folder.
Off until it's turned on.

![The Stereo Sound tab: how many are done and to do, the hours it runs, which libraries, and the sound settings](screenshots/stereo-sound.png)

- **Which tracks.** The one that plays first, if it's surround; and your language, if it's there only in surround.
- **Your language.** A new install starts with the one Windows is shown in (English, if that isn't in the list), and any of
  about 50 can be chosen. (On Linux it's the server's.) One set up before there was a choice stays with English.
- **Kinds of a language.** Spanish, Portuguese, French, Chinese and Dutch can be chosen by kind: Spain or Latin America,
  Portugal or Brazil, France or Canada, Mandarin or Cantonese, Netherlands or Belgium. Many files only say "Spanish", though.
  The kind is told by a fuller language code (`es-419`) or the track's title ("Latino", "VFQ"), where there is one. A track
  that says it's your kind is used first, then one that doesn't say, then any other of that language (but never Cantonese for
  Mandarin, or the other way round). The new track's title says which kind it is.
- **Your language first** (can be turned off): in the files it does, it's put first and is the one that plays by default.
  Files where it already would play aren't touched just for that, unless the second tick says so: Plex picks the first
  track in the account's language by itself. (It doesn't tell kinds apart, so a file where another kind comes first is put
  in order.) A file without your language is left in its own order.
- **Changing the language later** asks what to do with the films already there: leave them, and those of them still to do, with
  the language they had, or look at them all again. **Do Those Too…** changes your mind later. A stereo track that's
  already been added stays.
- **Several dubs in your language** (going by the tracks' titles): the first one stays the one that plays, and the new track is made
  from it. Another dub isn't put before it for being in stereo.
- **Subtitles** are marked to match (in MKVs): with sound in your language, only the forced, or signs and songs, ones
  come on, else none; with no such sound, the full ones in your language. All of them stay in the file.
- **Nothing's replaced on trust.** The new file is made beside the original, then both are compared: every picture and
  sound track has to be the same, byte for byte, with the HDR details, the right length and in step; and every subtitle,
  font and chapter has to be there (those are counted, not compared). It also has to be safely on the disk, in case the
  power goes. If anything's wrong, the original stays.
- **Originals** are kept for 7 days in `StormKeeper Originals` at the top of the same drive (so keeping one
  is a rename, not a copy; a `.plexignore` there keeps Plex out of it), then deleted. **What's Been
  Done** can put one back until then, and says how many are kept and how much room they take. If the film has been
  renamed, replaced or deleted in the meantime, its original stays 30 days longer, then goes too.
- **When something's in the way.** If Plex stops answering (it may be updating itself), the run waits ten minutes, then
  stops until next time; nothing is counted against the film. An ffmpeg that gets nowhere for ten minutes is ended. A
  read-only file is left alone, and not counted as a failure, until Read-only is taken off it. A file that fails twice
  is left alone too: **Try Failed Ones Again**, in What's Been Done, gives those another go.
- **MKV, MP4 and M4V** keep their name and type, so Plex sees the same film. AVI, WMV and other old types would have to
  become MKVs, which Plex may take for a different file and so lose changes made by hand. They're left alone unless
  that's ticked.
- **At night**, between the hours chosen, several files at once at low priority. Backups go first, a file that's begun is
  finished, and one that's being watched, or arrived in the last half hour, is left for later.
- A power cut part way through is put right at the next start.

## Good to know

![The Settings tab: the backup folder, how often each kind runs and how many are kept](screenshots/settings.png)

- **Plex keeps running.** Its databases are copied with SQLite's own backup functions, so each copy is from a single
  moment even while Plex writes. Each copy is then checked with Plex's own SQLite. Stop Plex While Copying is there in
  Settings if you want it; it pauses StormAmp's Keep Plex Running, which would otherwise start Plex again mid-copy.
  Plex is found in Program Files, where its own setup says it is, or where it's running from. If it runs where this app
  can't stop it (as a service, or as another Windows user), stopping it says so rather than carrying on.
- **Backups made another way** with the same names and layout (`yy-mm-dd_HHmmss_PlexFullBackup`, `..._PlexDBBackup`) show
  on the Backups tab too, and can be restored, when they're in the same folder.
- **Old backups are cleaned up by themselves**, only after a good new one of the same kind: the newest good ones are kept,
  as many as Settings says. One with warnings doesn't count as good. With Clean Up Old Backups Made by External Method Too on
  (it's off until you tick it), those count and go like its own; saving that names the ones that will go and asks first, and
  ones that arrive later go as the count moves on, without asking again. Clean Up Now, on the Backups tab,
  does it at once, after showing the list. Nothing else in the folder is ever touched.
- **Two computers, one folder.** Each only counts, cleans up and clears its own backups; the other's are listed, marked
  with its name, and can be restored. A backup that loses a lot of files part way (a drive dropping, say) finishes with a
  warning, so it never pushes a whole one out. If there are no playlists, the playlist backup just says so.
- **Playlist backups** can have a folder of their own, be CSV files, M3U8 files or both, and be of all your playlists or only
  the ones you choose, with or without any made later. Ones made before they had their own folder stay where they are, are
  still listed, and count towards the number kept. A playlist that's deleted and made again counts as a new one.
- **Restoring playlists.** Pick a playlist backup on the Backups tab and Restore…, or Playlists From Files… for any CSV,
  M3U or M3U8. Tick the ones you want. Songs are found with StormAmp's own matching (file path, then another drive letter,
  then title, artist and length), and you're asked about any it isn't sure of. Each is made as a new playlist, and what's
  in Plex already is never changed: a name that's taken gets a number. Anything left out is listed in a file. With
  StormAmp installed, music playlists are restored there (Edit Mode, Import…), and only video and photo ones here.
- **StormAmp.** If StormAmp Server is installed, playlists are left to it, and the Status tab shows how its last playlist
  backup went (red if it failed, or there's been none for three days). StormAmp covers music playlists; video ones are
  still in the database backups.
- <a name="restoring"></a>**Restoring** copies the backup beside Plex's folder and checks it first, then closes Plex just for the swap. What was
  there is kept as `....before-restore-<date>` until you delete it.
- **A full backup drive.** Old backups only go after a good new one, so once the drive is too full for the next one,
  every backup fails, and says so, until you delete one yourself (Backups tab, Delete or Clean Up Now).
- <a name="keep-plex-running"></a>**Keep Plex Running** (off until you tick it, in Settings or the tray's menu), the same as StormAmp's: checks every 30
  seconds and starts Plex Media Server if it's been missing twice in a row. It leaves Plex's own updates alone, waits 5
  minutes between tries, and never starts Plex while a backup or restore has it stopped. It only works while you're signed
  in to Windows, and gives Plex's own start two minutes to go first. It never starts a second Plex beside one that's
  running anywhere else on the PC. Where StormAmp is doing it (its tray icon or its service), this one stands back.
- **Starting with Windows** is a tick box in the setup, and in Settings afterwards.
- **Uninstalling** leaves your backups, the settings folder, any kept originals (`StormKeeper Originals` on
  each media drive, or `Plex Server Extension Originals` for ones kept before 1.13.0) and any `....before-restore-<date>` folders beside Plex's data. Delete those yourself if you don't want them.
- <a name="dotnet"></a>**It needs the .NET 10 Desktop Runtime (x64)** from Microsoft. If this PC doesn't have it, the setup has one more tick box, already
  ticked: it downloads it from Microsoft's own site (60 MB), checks it's exactly the file expected, and installs it. That's
  for everyone on the PC, so Windows asks for permission; StormKeeper itself never needs that. Any 10.0 version will do, and one that's there is left alone.
  - Untick it to [install it yourself](https://dotnet.microsoft.com/download/dotnet/10.0) (the .NET **Desktop** Runtime, x64), then carry on.
  - If it can't be had (you're offline, the download is blocked, or permission isn't given), the setup says why, changes nothing of
    StormKeeper's, and lets you try again.
  - A setup run silently never downloads it or asks: without it, it stops with exit code 1 and changes nothing.
  - Windows Update keeps it up to date if "Receive updates for other Microsoft products" is on (Windows Update, Advanced options).
    Uninstalling StormKeeper leaves it, as other programs may use it.
- **Updating** is done by the app itself, or by hand: see [Updates](#updates).
- **Dark or light** follows Windows' own setting for apps, changing with it while it's open.
- It runs while you're signed in to Windows. One missed while the computer was off or signed out runs when it's next on; one
  that fails is tried again after 1 hour, then 4.
- A backup holds Plex's registry settings, and they include your Plex sign-in: keep the folder private.

## Updates

From 1.13.0 the app updates itself from this project's [releases](https://github.com/Link1565v2/StormKeeper-Public/releases). 1.12.0
and older can't, so that first one has to be installed by hand. Running a new setup yourself always works too: it closes the app
by itself and opens it again after, unless it's busy (then it says so and offers to try again).

- **Settings, Updates…** has the choices: Off, Tell Me, **Download and Ask** (the default: a new version is downloaded and checked, and
  installed when you say) or Automatic (installed by itself once nothing has run for 15 minutes, nothing's due in the next 30 and
  the window's closed). Stable or Beta, Skip This Version, and what's new are there as well. **Check for Updates** is there and
  in the tray's menu.
- **What it asks for.** GitHub's public list of releases, a couple of minutes after the app starts and then once a day, and the setup
  itself. There's no sign-in, and nothing about you, your PC or Plex is sent (as with any website, GitHub sees your internet
  address). Being offline is never a failure notice: it's tried again an hour later. Off asks for nothing.
- **Only this project's own setups.** Each release has a list, `release.json`, with the setup's size and SHA-256, signed with the
  project's own key. The app has the public half, and takes nothing that isn't signed with it or isn't what the list says; it's
  checked again just before it runs. A version that's older, or was built before the one you have, is never offered.
- **Installing** never interrupts a backup, restore or stereo sound: it waits until they've finished. The app closes for about a minute
  while its setup runs with no windows, then goes on in the tray, with the same settings, folder and Start With Windows choice.
  The FFmpeg that comes with StormKeeper is updated with it (so the whole download is about 44 MB); a copy whose folder you've chosen yourself is
  never touched, and is still the one used.
- **If a new version needs a newer .NET** than this PC has, updating by itself changes nothing and says so. Run that version's setup from
  the [releases](https://github.com/Link1565v2/StormKeeper-Public/releases) yourself, and it offers to install it. The older .NET stays, so Roll Back… still works.
- **If the new version doesn't start**, the one before is put back and says so, and Automatic leaves that version alone. **Roll Back…** goes back
  to the version before the last update whenever you like.
- **Developer Mode** (off unless turned on, in the same window) is for people changing this app's own code, or running a fork of it. While
  it's on, releases aren't looked for, downloaded or installed, so an update can't replace your own build, and Check for Updates
  isn't in the tray's menu. A copy run from the folder it was built in never updates itself, Developer Mode or not.
- **A fork with releases of its own**: `tools\make_release_key.ps1` makes its key. Put the public half and the repository in `src\Updates.cs`
  (`PublicKey`, `Repo`), or, for one PC, in `updates\feed.json` in the settings folder: `{"Repo": "owner/name", "Key": "the public key"}`.

Settings, what's happened so far and the log are in `%LOCALAPPDATA%\Plex Backup` (the app's name until 1.6.0; it was Plex Server Extension from then until 1.13.0).

## Building

- Building needs the .NET 10 SDK.
- FFmpeg is [Gyan Doshi's essentials build](https://www.gyan.dev/ffmpeg/builds), the version and SHA-256 in `tools\ffmpeg.json`: `publish.ps1`
  downloads it once, to `cache`. `tools\ffmpeg_source.ps1` makes `dist\ffmpeg-<version>-source.zip`, its source and its libraries', which
  goes on every release beside the setup: without it there's no release. FFmpeg's security fixes only reach people in a new
  StormKeeper, so look at [its list](https://ffmpeg.org/security.html) now and then.
- `publish.ps1` makes `dist\StormKeeper.exe` and `dist\StormKeeperSetup.exe`. It takes StormAmp's matcher (`matcher.py`,
  `textsearch.py`, `parsers.py`, as last committed) and the small Python StormAmp's installer uses from a StormAmp checkout (`-StormAmp <folder>`).
  Then, for a version number not released yet, it pushes `main` and makes the GitHub release with the setup and the two Linux downloads attached
  (`tools\release.ps1`, which can also be run alone; `-DryRun` shows what it would do). It does nothing if anything is
  not committed, or if the setup or the Linux downloads in `dist` weren't built from the code as it is now, and `publish.ps1 -NoRelease` skips
  it. The release only shows once the setup and its signed list are on it. `-Beta` makes it a pre-release, for copies set to Beta (each
  needs a version number of its own).
- The .NET Desktop Runtime the setup offers is the one in `tools\dotnet.iss`: its version, address and SHA-256. `publish.ps1` won't build a
  release unless that's Microsoft's newest; `tools\dotnet_runtime.ps1 -Update` writes the newest there, once its SHA-512 and Microsoft's
  signature are right. The Linux downloads have .NET inside, which comes from the SDK that builds them: a release needs it to be that same version. To move to a later .NET, change `DotNetMajor` there first, and `TargetFramework` in the project.
- Publishing a release also starts `.github/workflows/docker-image.yml` on GitHub: it builds the Docker image for x64 and ARM64, tries each on
  its own kind of machine, and puts them on ghcr.io. A pre-release becomes `beta`, not `latest`. Run by hand, it builds and tries without publishing.
- Releases are signed with `private\release-signing\plex-server-extension-release-key.pem`, which isn't in git. **Keep a copy of it somewhere
  safe**: without it no installed copy would take another update. Without the key there's no release.
- `tools\make_brand.ps1` draws the icon and everything in `branding`, to go with StormAmp's.
- `Tests.exe <new empty folder> languages` runs just the tests of languages and their kinds. For Linux, see [linux/README.md](../linux/README.md#tests).
- `Tests.exe <new empty folder> stereo [folder of copies]` runs just the stereo tests (and does each copy, in place).
- Tests: `dotnet run -c Release --project tests -- <a new, empty folder>` (about 5 minutes). They use a stand-in Plex and
  never touch the real one's data, its registry key or StormAmp's. They do run the real Plex's own `Plex SQLite.exe`, on
  the stand-in's files only, and keep any originals inside the test folder.
- `Tests.exe <new empty folder> updates` runs just the update tests (a few seconds). `tests\update-for-real.ps1 -Work <new empty folder>`
  carries out real updates between test builds, a failed one and a Roll Back among them, apart from an installed copy.
- `tests\dotnet-setup.ps1 -Work <new empty folder>` tries the setup with .NET there, missing and impossible to get, using a stand-in for
  Microsoft's: nothing is installed for real, and its windows are never shown.
- `PLEXBACKUP_DATA` and the other `PLEXBACKUP_*` variables (src\Config.cs) give a test copy of the app its own settings
  (and its own Start With Windows entry).

## Licence

GNU Affero General Public License v3.0, the same as StormAmp. See [LICENSE](../LICENSE).

The setup also has FFmpeg in it (`ffmpeg.exe` and `ffprobe.exe`): programs of their own, under the [GNU General Public License,
version 3](https://www.gnu.org/licenses/gpl-3.0.html), which is in the app's `ffmpeg` folder. Their source, with that of the libraries in them, is
`ffmpeg-<version>-source.zip`, beside the setup on the [release](https://github.com/Link1565v2/StormKeeper-Public/releases) they came with. FFmpeg is a
trademark of Fabrice Bellard.

using System.Net;
using System.Text;
using PlexBackupApp;

// What the audit of 1.12.0 found, put right. Nothing here needs the stand-in Plex program or makes a film:
//   Tests.exe <an empty working folder> fixes
static partial class Tests
{
    static void Fixes(string root)
    {
        Console.WriteLine("Fixes from the audit");
        Directory.CreateDirectory(root);
        Env.Data = Path.Combine(root, "data");
        Env.StormAmpFolder = "none";
        Stereo.KeptBase = Path.Combine(root, "top of the drive");
        Stereo.Forget();
        var none = CancellationToken.None;
        var p = new Progress();
        string me = Environment.MachineName;

        // ---- files that go while a backup's copied
        string from = Path.Combine(root, "from"), to = Path.Combine(root, "to");
        Directory.CreateDirectory(from);
        for (int i = 0; i < 10; i++) File.WriteAllText(Path.Combine(from, $"{i}.txt"), "x");
        var c = Files.Copy(from, to, Enumerable.Range(0, 60).Select(i => new Files.Entry($"{i}.txt", 1)).ToList(), p, none);
        Check("files that have gone are counted, not copied", c.files == 10 && c.gone == 50 && c.failed.Count == 0, $"{c.files} {c.gone} {c.failed.Count}");
        Check("a few gone is Plex tidying; a lot is a warning", !Files.TooManyGone(0, 0) && !Files.TooManyGone(20, 500) && Files.TooManyGone(21, 500) && !Files.TooManyGone(4000, 400000) && Files.TooManyGone(4001, 400000));

        // ---- the backup folder going part way through
        string held = Path.Combine(from, "held.txt"), away = Path.Combine(root, "away");
        File.WriteAllText(held, "x");
        string why;
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var t = new Thread(() => { Thread.Sleep(400); Directory.Delete(away, true); }) { IsBackground = true };
            t.Start();
            why = Fails(() => Files.Copy(from, away, new[] { new Files.Entry("held.txt", 1) }, p, none));
        }
        Check("a backup folder that's gone stops the copy, rather than a try at every file", why != null && why.Contains("can't be reached"), why ?? "it went on");
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            c = Files.Copy(from, to, new[] { new Files.Entry("held.txt", 1) }, p, none);
        Check("...but one file that can't be read is still only a warning", c.failed.Count == 1 && c.failed[0].StartsWith("held.txt"));

        // ---- two computers, one folder
        string shared = Path.Combine(root, "shared");
        string Made(string name, string computer, string end = "")
        {
            string d = Path.Combine(shared, name + end);
            Directory.CreateDirectory(Path.Combine(d, "x"));
            if (computer != null) Store.SaveTo(Path.Combine(d, Backups.InfoFile), new BackupInfo { Kind = Kind.Full, Computer = computer });
            return d;
        }
        Made("26-01-01_050000_PlexFullBackup", "OTHER-PC"); Made("26-02-01_050000_PlexFullBackup", me); Made("26-03-01_050000_PlexFullBackup", "OTHER-PC");
        Made("26-04-01_050000_PlexFullBackup", me.ToLower()); Made("26-05-01_050000_PlexFullBackup", me);
        var extra = Backups.Extra(shared, Kind.Full, 2, true);
        Check("another computer's backups aren't counted, and never go", extra.Count == 1 && Path.GetFileName(extra[0].Path) == "26-02-01_050000_PlexFullBackup", string.Join(", ", extra.Select(b => Path.GetFileName(b.Path))));
        var all = Backups.List(shared);
        Check("...but are listed, with whose they are", all.Count == 5 && all.Count(b => b.Status == "Good (made on OTHER-PC)") == 2 && all.Count(b => b.Status == "Good") == 3, string.Join(", ", all.Select(b => b.Status)));
        string theirs = Made("26-06-01_050000_PlexFullBackup", null, Backups.Partial), ours = Made("26-06-02_050000_PlexFullBackup", null, Backups.Partial), old = Made("26-06-03_050000_PlexFullBackup", null, Backups.Partial);
        File.WriteAllText(Path.Combine(theirs, Backups.MakerFile), "OTHER-PC");
        Backups.Mark(ours);
        string theirGoing = Made("26-06-04_050000_PlexFullBackup", "OTHER-PC", Backups.Deleting), ourGoing = Made("26-06-05_050000_PlexFullBackup", me, Backups.Deleting);
        Backups.ClearUnfinished(shared, p);
        Check("an unfinished one another computer is making is left; this one's, and unmarked ones, are cleared", Directory.Exists(theirs) && !Directory.Exists(ours) && !Directory.Exists(old) && Directory.Exists(theirGoing) && !Directory.Exists(ourGoing));
        Check("...and the whole ones are all still there", Backups.List(shared).Count == 5);

        // ---- a link inside a backup made another way
        string outside = Path.Combine(root, "not a backup"), linked = Made("26-07-01_050000_PlexFullBackup", "OTHER-PC");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "mine.txt"), "keep me");
        File.WriteAllText(Path.Combine(linked, "x", "in it.txt"), "x");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(linked, "x", "link")}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })) mk.WaitForExit();
        bool isLink = File.Exists(Path.Combine(linked, "x", "link", "mine.txt"));
        Backups.Delete(linked, p, "Deleting…");
        Check("deleting a backup takes a link in it away, not what it points at", isLink && !Directory.Exists(linked) && !Directory.Exists(linked + Backups.Deleting) && File.ReadAllText(Path.Combine(outside, "mine.txt")) == "keep me");
        string through = Path.Combine(root, "through");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{through}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })) mk.WaitForExit();
        Check("the top of a film's drive is found through a link, and plainly", Stereo.DriveTop(Path.Combine(through, "a", "film.mkv")) == Path.GetPathRoot(root) && Stereo.DriveTop(Path.Combine(outside, "film.mkv")) == Path.GetPathRoot(root));
        Directory.Delete(through);

        // ---- a stand-in Plex: no playlists, one film, and it can stop answering
        string film = Path.Combine(root, "lib", "Film.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(film));
        File.WriteAllText(film, "not really a film");
        File.SetLastWriteTimeUtc(film, DateTime.UtcNow.AddHours(-2));
        string keptFilm = Path.Combine(root, "lib", Stereo.KeptFolder, "261201_050000_Film.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(keptFilm));
        File.WriteAllText(keptFilm, "an original");
        File.SetLastWriteTimeUtc(keptFilm, DateTime.UtcNow.AddHours(-2));
        // (one kept before 1.13.0, when the app and its folder had another name)
        string keptOld = Path.Combine(root, "lib", Stereo.OldKeptFolder, "261201_050000_Film.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(keptOld));
        File.Copy(keptFilm, keptOld);
        void Book(StereoBook b) { Store.Save("stereo.json", b); Stereo.Forget(); }
        bool down = false, lists = false;
        int asked = 0;
        using var web = new HttpListener();
        web.Prefixes.Add("http://localhost:18735/");
        web.Start();
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var x = web.GetContext();
                    string q = x.Request.Url.AbsolutePath;
                    object one = new { ratingKey = "1", title = "Film", year = 2001, type = "movie", Media = new[] { new { Part = new[] { new { file = film, Stream = new object[] { new { streamType = 2, channels = 6, languageTag = "en", @default = true } } } } } } };
                    object two = new { ratingKey = "2", title = "Film", year = 2001, type = "movie", Media = new[] { new { Part = new[] { new { file = keptFilm, Stream = new object[] { new { streamType = 2, channels = 6, languageTag = "en", @default = true } } } } } } };
                    object three = new { ratingKey = "3", title = "Film", year = 2001, type = "movie", Media = new[] { new { Part = new[] { new { file = keptOld, Stream = new object[] { new { streamType = 2, channels = 6, languageTag = "en", @default = true } } } } } } };
                    object o = new { totalSize = 0 };
                    if (q == "/library/sections") o = new { Directory = new[] { new { key = "1", type = "movie", title = "Films" } } };
                    else if (q == "/library/sections/1/all" || q.StartsWith("/library/metadata/")) o = new { totalSize = 3, Metadata = new[] { one, two, three } };
                    else if (q == "/status/sessions") { asked++; if (down) x.Response.StatusCode = 503; }
                    else if (q == "/playlists" && lists) o = new { totalSize = 1, Metadata = new[] { new { ratingKey = "9", title = "Evening" } } };
                    else if (q == "/playlists/9/items" && lists) o = new { totalSize = 1, Metadata = new[] { one } };
                    x.Response.OutputStream.Write(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { MediaContainer = o })));
                    x.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
        }) { IsBackground = true }.Start();
        string url = Env.PlexUrl;
        Env.PlexUrl = "http://localhost:18735";
        try
        {
            // ---- no playlists
            var s = new Settings { Folder = Path.Combine(root, "lists") };
            bool nothing = false;
            try { PlaylistJob.Run(s, p, none); } catch (NothingException) { nothing = true; }
            Check("no playlists: nothing to do, and nothing left in the folder", nothing && Directory.GetFileSystemEntries(s.Folder).Length == 0);
            var run = new Runner { Settings = s };
            string told = null;
            run.Told += (title, text, good) => told = $"{title}: {text} ({(good ? "good" : "bad")})";
            run.Start(Kind.Playlists, true);
            while (run.Busy != null) Thread.Sleep(20);
            var j = run.State.Playlists;
            Check("...by itself: not a failure, no notice, not tried again", j.Ok && j.RetryAt == null && j.Tries == 0 && j.Message.Contains("no playlists") && told == null, $"{j.Ok} {j.RetryAt} {j.Message} {told}");
            run.Start(Kind.Playlists, false);
            while (run.Busy != null) Thread.Sleep(20);
            Check("...asked for by hand: said, and not as a fault", told == "Playlist backup: Plex has no playlists to back up. (good)", told ?? "nothing said");
            lists = true;
            var made = PlaylistJob.Run(s, p, none);
            var inIt = Directory.GetFiles(made.Folder).Select(Path.GetFileName).Order().ToList();
            Check("with one, it's backed up as before, with no maker's mark left in it", made.Info.Warnings.Count == 0 && inIt.SequenceEqual(new[] { "backup-info.json", "Evening.csv", "Evening.m3u8" }) && Directory.GetDirectories(s.Folder).Length == 1, string.Join(", ", inIt));
            lists = false;

            // ---- whole backups still come out good (the stand-in Plex's files, with nothing running)
            if (!Plex.Found) MakePlex(root);
            var bs = new Settings { Folder = Path.Combine(root, "whole") };
            foreach (var kind in new[] { Kind.Database, Kind.Full })
            {
                var o = BackupJob.Run(kind, bs, p, none);
                var item = Backups.List(bs.Folder).First(b => b.Path == o.Folder);
                Check($"{Text.Name(kind)}: good, this computer's, no maker's mark or unfinished folder left", o.Info.Warnings.Count == 0 && item.Here && item.Status == "Good" && !File.Exists(Path.Combine(o.Folder, Backups.MakerFile)) && Directory.GetDirectories(bs.Folder, "*" + Backups.Partial).Length == 0 && RestoreJob.Source(item, kind == Kind.Full) != null, string.Join(" | ", o.Info.Warnings));
            }

            // ---- stereo: a library that takes in the kept originals
            using (var api = new PlexApi())
            {
                var found = Stereo.Find(new StereoSettings(), api, p, none);
                Check("a kept original that Plex lists as a film isn't done too", found.Count == 1 && found[0].File == film, string.Join(", ", found.Select(x => x.File)));
            }

            // ---- stereo: read-only films
            Book(new StereoBook { Files = { [film] = new StereoRecord { Title = "Film", Result = "failed", Why = "It's a read-only file.", Tries = 2, Size = new FileInfo(film).Length, Ticks = File.GetLastWriteTimeUtc(film).Ticks, Rule = new StereoSettings().Rule } } });
            using (var api = new PlexApi())
            {
                File.SetAttributes(film, FileAttributes.ReadOnly);
                var shut = Stereo.Find(new StereoSettings(), api, p, none);
                bool said = File.ReadAllText(Log.File_).Contains("1 left alone, as it's a read-only file");
                File.SetAttributes(film, FileAttributes.Normal);
                var open = Stereo.Find(new StereoSettings(), api, p, none);
                Check("a read-only film isn't in the run, and the log says so", shut.Count == 0 && said, $"{shut.Count} {said}");
                Check("...and is once that's taken off, even after failing twice for it before", open.Count == 1 && open[0].File == film, open.Count.ToString());
            }
            Book(new StereoBook());

            // ---- stereo: Plex stops answering
            string tools = Path.Combine(root, "tools");
            Directory.CreateDirectory(tools);
            foreach (var f in Directory.GetFiles(AppContext.BaseDirectory)) File.Copy(f, Path.Combine(tools, Path.GetFileName(f)));
            File.Copy(Environment.ProcessPath, Path.Combine(tools, "ffprobe.exe"));
            File.Copy(Environment.ProcessPath, Path.Combine(tools, "ffmpeg.exe"));
            var with = new StereoSettings { FFmpeg = tools, AtOnce = 1, KeepDays = 0 };
            byte[] was = File.ReadAllBytes(film);
            (Stereo.PlexWait, Stereo.PlexAsk) = (TimeSpan.FromSeconds(1.5), TimeSpan.FromMilliseconds(200));
            down = true;
            var r = Stereo.RunAll(with, () => false, new Progress(), none);
            Check("Plex not answering: waited for, then the run stops, and says so", r.done == 0 && r.failed == 0 && r.note != null && r.note.Contains("goes on next time") && asked > 2, $"{r} asked {asked}");
            Check("...nothing is counted against the film, which is as it was", !Stereo.Records().Any() && Stereo.Wanted(film, with.Rule) && File.ReadAllBytes(film).SequenceEqual(was));

            // ---- stereo: an ffmpeg that's stuck
            Stereo.Stall = TimeSpan.FromSeconds(2);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            why = Fails(() => Stereo.Probe(tools, film, none));
            Check($"a stuck ffprobe is ended ({clock.Elapsed.TotalSeconds:0.0} s)", why != null && why.Contains("stopped getting anywhere") && clock.Elapsed < TimeSpan.FromSeconds(30) && System.Diagnostics.Process.GetProcessesByName("ffprobe").All(x => { try { return x.MainModule.FileName != Path.Combine(tools, "ffprobe.exe"); } catch { return true; } }), why ?? "it came back");
            Stereo.Stall = TimeSpan.FromMinutes(10);
            if (Stereo.FindTools("") is string real)
            {
                why = Fails(() => Stereo.Probe(real, film, none));
                Check("...and a real one still answers as before", why != null && why.StartsWith("It couldn't be read"), why ?? "read it");
                // (a short film made here, done with no original kept, so nothing is written outside this folder)
                Tests.tools = real;
                string shortFilm = Path.Combine(root, "lib", "Short.mkv");
                FF("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=24:duration=6", "-f", "lavfi", "-i", "sine=440:duration=6:sample_rate=48000", "-c:v", "libx264", "-ac", "6", "-c:a", "ac3", "-metadata:s:a:0", "language=eng", shortFilm);
                bool did = Stereo.Do(shortFilm, "Short", new StereoSettings(), real, 7, (_, _) => { }, none, new PlexApi());
                string keptAt = Path.Combine(Stereo.KeptBase, Stereo.KeptFolder);
                Check("...its original kept where the tests say, with a note for Plex to leave the folder alone", Stereo.Records().Any(x => x.file == shortFilm && x.r.Kept != null && x.r.Kept.StartsWith(keptAt) && File.Exists(x.r.Kept)) && File.ReadAllText(Path.Combine(keptAt, ".plexignore")).Contains("\n*\n"));
                var sound = Stereo.Probe(real, shortFilm, none).Of("audio");
                Check("...and a real film is still done, with Plex asked first", did && sound.Count == 2 && sound[0].Title == Stereo.TrackTitle && Directory.GetFiles(Path.Combine(root, "lib"), "*.stereo-*").Length == 0, $"{did} {sound.Count}");
            }
            down = false;
        }
        finally { Env.PlexUrl = url; web.Stop(); }

        // ---- a clock that was far ahead when a backup ran
        var late = new Runner();
        late.SaveSettings(new Settings { Folder = Path.Combine(root, "whole"), Full = new(), Database = new() { Repeat = Repeat.Daily, Minutes = 300 } });
        late.State.Database.Since = DateTime.Now.AddYears(2);
        Check("done up to a date far ahead (the clock was wrong): still due within the day", late.Next(Kind.Database) is DateTime due && due > DateTime.Now && due < DateTime.Now.AddDays(1.01), late.Next(Kind.Database).ToString());
        late.Began = DateTime.Now.AddDays(-2);
        Check("and it comes due, rather than always being still to come", late.Next(Kind.Database) is DateTime missed && missed <= DateTime.Now, late.Next(Kind.Database).ToString());
        late.Began = DateTime.Now.AddYears(2);
        Check("the same when the app started while the clock was ahead", late.Next(Kind.Database) is DateTime today && today < DateTime.Now.AddDays(1.01), late.Next(Kind.Database).ToString());

        // ---- cut short while a backup had Plex stopped
        if (!Plex.Found) MakePlex(root);
        Plex.Stop();
        PlexStopped.Resume();
        Check("no note that a backup stopped Plex: it isn't started", !Plex.IsRunning);
        PlexStopped.Begin();
        PlexStopped.Resume();
        Check("cut short with Plex stopped for a backup: started again at the next start", Plex.IsRunning && !File.Exists(Store.PathOf("plex-stopped.txt")));
        Plex.Stop();
        Check("...and stopped again by the test", !Plex.IsRunning);

        // ---- stereo: failed ones tried again
        var stamp = new FileInfo(film);
        Book(new StereoBook { Files = { [film] = new StereoRecord { Title = "Film", Result = "failed", Why = "Plex Media Server isn't answering. Is it running?", Tries = 2, Size = stamp.Length, Ticks = stamp.LastWriteTimeUtc.Ticks, Rule = "2e" } } });
        Check("failed twice: left alone", !Stereo.Wanted(film, "2e"));
        Check("...until asked to try them again", Stereo.RetryFailed() == 1 && Stereo.Wanted(film, "2e") && Stereo.RetryFailed() == 0);
        Stereo.Forget();
        Check("...which is remembered", Stereo.Wanted(film, "2e"));

        // ---- stereo: kept originals whose film has gone
        string keptDir = Path.Combine(root, "kept");
        Directory.CreateDirectory(keptDir);
        string K(string n) { string f = Path.Combine(keptDir, n); File.WriteAllText(f, "original"); return f; }
        var now = DateTime.Now;
        string gone = K("gone.mkv"), there = K("there.mkv"), loose = K("loose.mkv");
        Book(new StereoBook
        {
            Files =
            {
                [Path.Combine(root, "lib", "Renamed Since.mkv")] = new StereoRecord { Title = "Gone", Result = "done", Kept = gone, KeepUntil = now.AddDays(-1) },
                [film] = new StereoRecord { Title = "There", Result = "done", Kept = there, KeepUntil = now.AddDays(Stereo.LastDays + 10), Size = stamp.Length, Ticks = stamp.LastWriteTimeUtc.Ticks },
            },
            Loose = { new StereoLoose { Kept = loose, Until = now.AddDays(Stereo.LastDays + 5) }, new StereoLoose { Kept = Path.Combine(root, "drive not attached", "x.mkv"), Until = now.AddDays(-9) } }
        });
        Check("originals kept: how many, and how big", Stereo.KeptNow() == (3, 24), Stereo.KeptNow().ToString());
        Check("a film that's gone: its original stays past its time", Stereo.DeleteOld(now) == 0 && File.Exists(gone));
        Check($"...for {Stereo.LastDays} days more", Stereo.DeleteOld(now.AddDays(Stereo.LastDays - 2)) == 0 && File.Exists(gone) && File.Exists(loose));
        Check("...then goes", Stereo.DeleteOld(now.AddDays(Stereo.LastDays)) == 1 && !File.Exists(gone) && File.Exists(loose) && File.Exists(there));
        Check("...as do one whose film was replaced, and the film's own, when their time's up", Stereo.DeleteOld(now.AddDays(Stereo.LastDays + 11)) == 2 && !File.Exists(loose) && !File.Exists(there) && File.Exists(film));
        Stereo.Forget();
        var book = Store.Load<StereoBook>("stereo.json");
        Check("one on a drive that isn't attached is still remembered", book.Loose.Count == 1 && book.Files.Values.All(x => x.Kept == null), $"{book.Loose.Count}");
    }
}

using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using PlexBackupApp;

// Tests against a stand-in Plex: this same program, copied under the name "Plex Media Server.exe", which keeps writing to
// a database of its own. The real Plex, its registry key and StormAmp's are never touched.
//   dotnet run --project tests -- <an empty working folder>

static class Db
{
    [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] f, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_exec(IntPtr db, byte[] sql, Cb cb, IntPtr a, IntPtr e);
    delegate int Cb(IntPtr a, int n, IntPtr vals, IntPtr names);
    static byte[] U(string s) => Encoding.UTF8.GetBytes(s + "\0");
    public static IntPtr Open(string f) { if (sqlite3_open_v2(U(f), out var db, 6, IntPtr.Zero) != 0) throw new Exception("open " + f); sqlite3_busy_timeout(db, 5000); return db; }
    public static void Close(IntPtr db) => sqlite3_close(db);
    public static string Run(IntPtr db, string sql)
    {
        string got = null;
        int rc = sqlite3_exec(db, U(sql), (_, n, v, _) => { got = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(v)); return 0; }, IntPtr.Zero, IntPtr.Zero);
        return rc == 0 ? got : throw new Exception($"sql {rc}: {sql}");
    }
    public static string One(string f, string sql) { var db = Open(f); try { return Run(db, sql); } finally { Close(db); } }
}

static partial class Tests
{
    static int bad;
    static void Check(string what, bool ok, string more = "") { Console.WriteLine($"{(ok ? "  ok  " : " FAIL ")} {what}{(ok || more == "" ? "" : "  -> " + more)}"); if (!ok) bad++; }
    static string Fails(Action a) { try { a(); return null; } catch (BackupException e) { return e.Message; } }

    static int Main(string[] args)
    {
        if (Process.GetCurrentProcess().ProcessName == "Plex Media Server") return FakePlex();
        if (Process.GetCurrentProcess().ProcessName == "ffprobe") { Thread.Sleep(Timeout.Infinite); return 0; }      // (a stand-in that's stuck)
        string root = Path.GetFullPath(args[0]);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) { Console.WriteLine("Give an empty folder"); return 2; }
        // (needs nothing in the registry, so it can run beside the others)
        if (args.Length > 1 && args[1] == "languages") { try { LanguageTests(root); } catch (Exception e) { Console.WriteLine(e); bad++; } Console.WriteLine(bad == 0 ? "All passed" : $"{bad} FAILED"); return bad == 0 ? 0 : 1; }
        const string key = @"Software\PlexBackupTest";
        Env.Data = Path.Combine(root, "app");
        Stereo.KeptBase = Path.Combine(root, "top of the drive");      // (kept originals stay in the test's own folder)
        Env.PlexData = Path.Combine(root, "local", "Plex Media Server");
        Env.PlexExe = Path.Combine(root, "prog", "Plex Media Server.exe");
        Env.PlexSqlite = @"C:\Program Files\Plex\Plex Media Server\Plex SQLite.exe";
        Env.PlexKey = key + @"\Plex";
        Env.StormAmpKey = key + @"\StormAmp";
        Env.StormAmpKeeper = "PlexBackupTestKeeper";
        Env.StormAmpFolder = "none";
        using (var k = Registry.CurrentUser.CreateSubKey(Env.PlexKey)) { k.SetValue("FriendlyName", "Stand-in"); k.SetValue("PlexOnlineToken", "not-a-real-token"); }
        using (var k = Registry.CurrentUser.CreateSubKey(Env.StormAmpKey)) k.SetValue("KeepPlexRunning", 1, RegistryValueKind.DWord);
        try { if (args.Length > 1 && args[1] == "playlists") RestoringPlaylists(root); else if (args.Length > 1 && args[1] == "stereo") StereoTests(root, args.Length > 2 ? args[2] : null); else if (args.Length > 1 && args[1] == "keep") { MakePlex(root); KeepingPlex(); Plex.Stop(); } else if (args.Length > 1 && args[1] == "fixes") Fixes(root); else if (args.Length > 1 && args[1] == "updates") UpdateTests(root); else { LanguageTests(Path.Combine(root, "languages")); All(root); Fixes(Path.Combine(root, "fixes")); UpdateTests(Path.Combine(root, "updates")); } }
        catch (Exception e) { Console.WriteLine(e); bad++; }
        finally
        {
            foreach (var p in Process.GetProcessesByName("Plex Media Server")) try { if (p.MainModule.FileName == Env.PlexExe) p.Kill(); } catch { }
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
        Console.WriteLine(bad == 0 ? "All passed" : $"{bad} FAILED");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>Moves amounts between two tables for ever: their sum is always 1,000,000 at any one moment.</summary>
    static int FakePlex()
    {
        string lib = Path.Combine(AppContext.BaseDirectory, "..", "local", "Plex Media Server", "Plug-in Support", "Databases", Plex.LibraryDb);
        var db = Db.Open(lib);
        Db.Run(db, "PRAGMA journal_mode=WAL");
        var r = new Random();
        while (true)
        {
            int n = r.Next(1000);
            Db.Run(db, $"BEGIN IMMEDIATE; UPDATE a SET v=v-{n}; UPDATE pad SET b=randomblob(900) WHERE id%97={r.Next(97)}; UPDATE b SET v=v+{n}; COMMIT;");
            Thread.Sleep(3);
        }
    }

    static void MakePlex(string root)
    {
        string dbs = Plex.Databases;
        Directory.CreateDirectory(dbs);
        var db = Db.Open(Path.Combine(dbs, Plex.LibraryDb));
        Db.Run(db, "PRAGMA journal_mode=WAL");
        Db.Run(db, "CREATE TABLE a(v INTEGER); INSERT INTO a VALUES(600000); CREATE TABLE b(v INTEGER); INSERT INTO b VALUES(400000); CREATE TABLE note(t TEXT); INSERT INTO note VALUES('first'); CREATE TABLE pad(id INTEGER PRIMARY KEY, b BLOB); WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM c WHERE x<40000) INSERT INTO pad SELECT x, randomblob(900) FROM c;");
        Db.Close(db);
        File.Copy(Path.Combine(dbs, Plex.LibraryDb), Path.Combine(dbs, Plex.LibraryDb + "-2026-12-16"));
        void F(string rel, string text) { string p = Path.Combine(Plex.DataFolder, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); }
        for (int i = 0; i < 300; i++) F($@"Metadata\Movies\{i % 16:x}\{i}.bundle\Contents\poster-{i}", new string('p', i * 50));
        F(@"Metadata\" + string.Join('\\', Enumerable.Repeat("a-long-folder-name-of-plexs", 10)) + @"\deep.xml", "deep");
        F(@"Cache\c.tmp", "cache"); F(@"Updates\u.exe", "update"); F(@"Logs\Plex Media Server.log", "log"); F("Preferences.json", "{}");
        File.SetAttributes(Path.Combine(Plex.DataFolder, "Preferences.json"), FileAttributes.ReadOnly);
        Directory.CreateDirectory(Path.Combine(Plex.DataFolder, "Drivers"));
        // the stand-in program: this one, under Plex's name, and Plex's own SQLite tool where it's installed (used on the test's files only)
        string prog = Path.GetDirectoryName(Env.PlexExe);
        Directory.CreateDirectory(prog);
        foreach (var f in Directory.GetFiles(AppContext.BaseDirectory)) File.Copy(f, Path.Combine(prog, Path.GetFileName(f)));
        File.Copy(Environment.ProcessPath, Env.PlexExe);
    }

    static int KeepPlex { get { using var k = Registry.CurrentUser.OpenSubKey(Env.StormAmpKey); return (int)k.GetValue("KeepPlexRunning"); } }
    static int PlexPid => Process.GetProcessesByName("Plex Media Server").Where(p => { try { return p.MainModule.FileName == Env.PlexExe; } catch { return false; } }).Select(p => p.Id).FirstOrDefault();

    // ------------------------------------------------ restoring playlists, against a stand-in Plex that keeps what it's told
    static void RestoringPlaylists(string root)
    {
        Console.WriteLine("Restoring playlists");
        Env.Matching ??= Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\dist\matching"));
        string J(object o) => System.Text.Json.JsonSerializer.Serialize(o);
        object Song(string id, string title, string artist, string album, int ms, string file, string type = "track") =>
            new { ratingKey = id, title, type, grandparentTitle = artist, parentTitle = album, duration = ms, Media = new[] { new { Part = new[] { new { file } } } } };
        var music = Enumerable.Range(0, 700).Select(i => Song((20000 + i).ToString(), $"Number {i} Tune", "Artist", "Album", 61000 + i * 1000, $@"E:\Music\Artist\Album\{i:000} Number {i} Tune.flac")).ToList();
        music.Add(Song("5", "Somebody Else Entirely", "Nobody", "Other", 999000, @"E:\Music\Nobody\Other\01 Somebody Else Entirely.flac"));      // (the stale number in the file)
        music.Add(Song("30001", "Purple Horizon", "The Quiet Fields", "Dawn", 200000, @"E:\Music\The Quiet Fields\Dawn\03 Purple Horizon.flac"));
        music.Add(Song("30002", "Glass River", "Northern Tide", "First", 180000, @"E:\Music\Northern Tide\First\01 Glass River.flac"));
        music.Add(Song("30003", "Glass River", "Northern Tide", "Second", 240000, @"E:\Music\Northern Tide\Second\05 Glass River.flac"));
        var films = new List<object> { Song("40001", "A Film", "", "", 5400000, @"F:\Films\A Film (2001)\A Film.mkv", "movie") };
        var lists = new Dictionary<string, (string title, string type, List<string> ids)> { ["1"] = ("Big One", "audio", new() { "5" }) };
        var asked = new List<string>();
        int next = 100, dropAfter = int.MaxValue, failAdds = 0;
        using var web = new HttpListener();
        web.Prefixes.Add("http://localhost:18733/");
        web.Start();
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var c = web.GetContext();
                    var q = System.Web.HttpUtility.ParseQueryString(c.Request.Url.Query);
                    string path = c.Request.Url.AbsolutePath, how = c.Request.HttpMethod;
                    lock (asked) asked.Add(how + " " + path);
                    int at = int.Parse(c.Request.Headers["X-Plex-Container-Start"] ?? "0");
                    object Page(List<object> all) => new { MediaContainer = new { totalSize = all.Count, Metadata = all.Skip(at).Take(500) } };
                    IEnumerable<string> Ids() { string u = q["uri"]; const string pre = "server://machine1/com.plexapp.plugins.library/library/metadata/"; if (!u.StartsWith(pre)) throw new Exception(u); return u[pre.Length..].Split(','); }
                    void Take(List<string> to) { foreach (var i in Ids()) if (!to.Contains(i) && to.Count < dropAfter) to.Add(i); }
                    object body = null;
                    var part = path.Trim('/').Split('/');
                    if (path == "/identity") body = new { MediaContainer = new { machineIdentifier = "machine1" } };
                    else if (path == "/library/sections") body = new { MediaContainer = new { Directory = new[] { new { key = "7", type = "artist", title = "Music" }, new { key = "8", type = "movie", title = "Films" } } } };
                    else if (path == "/library/sections/7/all" && q["type"] == "10") body = Page(music);
                    else if (path == "/library/sections/8/all" && q["type"] == "1") body = Page(films);
                    else if (path == "/playlists" && how == "GET") body = Page(lists.Select(l => (object)new { ratingKey = l.Key, l.Value.title }).ToList());
                    else if (path == "/playlists" && how == "POST")
                    {
                        string id = next++.ToString();
                        lists[id] = (q["title"], q["type"], new());
                        Take(lists[id].ids);
                        body = new { MediaContainer = new { Metadata = new[] { new { ratingKey = id } } } };
                    }
                    else if (part.Length == 3 && how == "PUT") { if (failAdds > 0) c.Response.StatusCode = 500; else Take(lists[part[1]].ids); }
                    else if (part.Length == 3) body = Page(lists[part[1]].ids.Select(i => (object)new { ratingKey = i }).ToList());
                    else if (part.Length == 2 && how == "DELETE") lists.Remove(part[1]);
                    else c.Response.StatusCode = 404;
                    if (body != null) c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(J(body)));
                    c.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
        }) { IsBackground = true }.Start();
        Env.PlexUrl = "http://localhost:18733";

        // a backup of this app's: 700 from another drive, with numbers Plex no longer uses for them
        string folder = Path.Combine(root, "lists", "26-12-01_040000_PlexPlaylistBackup");
        Directory.CreateDirectory(folder);
        const string head = "playlist_order,metadata_id,title,metadata_type,duration_ms,file_path";
        void Csv(string name, IEnumerable<string> rows) => File.WriteAllLines(Path.Combine(folder, name + ".csv"), rows.Prepend(head), new UTF8Encoding(true));
        Csv("Big One", Enumerable.Range(0, 700).Reverse().Select(i => $@"{700 - i},5,Number {i} Tune,track,{61000 + i * 1000},F:\Music\Artist\Album\{i:000} Number {i} Tune.flac"));
        Csv("Mixed", new[] {
            @"1,9,Purple Horizon,track,200000,""D:\Downloads\renamed, thing.mp3""",           // moved and renamed: by title and length
            @"2,9,Glass River,track,0,D:\Downloads\x.mp3",                                     // two of them: to ask about
            @"3,9,Nothing Like Any Of These Whatsoever,track,1000,D:\Downloads\y.mp3",
            @"4,9,Number 3 Tune,track,64000,E:\Music\Artist\Album\003 Number 3 Tune.flac",
            @"5,9,Number 3 Tune,track,64000,E:\Music\Artist\Album\003 Number 3 Tune.flac" });  // the same again
        Csv("Films", new[] { @"1,9,A Film,movie,5400000,F:\Films\A Film (2001)\A Film.mkv" });
        File.WriteAllText(Path.Combine(folder, Backups.InfoFile), J(new BackupInfo { App = "Plex Backup", Kind = Kind.Playlists, Playlists = { new SavedPlaylist { File = "Mixed.csv", Title = "Mixed: Up?", Smart = true } } }));
        var b = new BackupItem(folder, Kind.Playlists, DateTime.Now, System.Text.Json.JsonSerializer.Deserialize<BackupInfo>(File.ReadAllText(Path.Combine(folder, Backups.InfoFile))));
        var p = new Progress();
        var none = CancellationToken.None;

        var saved = PlaylistRestore.In(b, none);
        Check("the playlists in a backup, with their real titles and kinds", string.Join("|", saved.Select(l => $"{l.Title},{l.Type},{l.Items},{l.Smart}")) == "Big One,audio,700,False|Films,video,1,False|Mixed: Up?,audio,5,True", string.Join("|", saved.Select(l => $"{l.Title},{l.Type},{l.Items},{l.Smart},{l.Error}")));
        var found = PlaylistRestore.Find(saved, p, none);
        var big = found.Lists[0].Entries;
        Check("700 from another drive letter are sure, whatever their old numbers", big.All(e => e.Status == "exact" && e.Method == "path-drive") && big[0].Choice == "20699", string.Join(",", big.Select(e => e.Status + " " + e.Method).Distinct()));
        var mix = found.Lists[2].Entries;
        Check("a renamed one by its title; an unsure one is asked about; one that isn't there", mix[0].Candidates.Contains("30001") && mix[1].Status == "review" && mix[1].Choice == null && mix[1].Candidates.Count >= 2 && mix[2].Status is "none" or "review" && mix[2].Choice == null && mix[3].Choice == "20003", string.Join(" | ", mix.Select(e => $"{e.Status} {e.Method} {e.Choice} [{string.Join(",", e.Candidates)}]")));
        Check("a film by its file", found.Lists[1].Entries[0].Choice == "40001" && found.Names["40001"].StartsWith("A Film"), found.Names.GetValueOrDefault("40001", ""));
        Check("finding changes nothing in Plex", asked.All(a => a.StartsWith("GET")));
        mix[0].Choice = "30001"; mix[1].Choice = "30003"; mix[2].Choice = null;
        var made = PlaylistRestore.Make(found, p, none);
        Check("new ones made in order, in pieces; a taken name numbered", lists.Count == 4 && lists["100"].title == "Big One (1)" && lists["100"].ids.SequenceEqual(Enumerable.Range(0, 700).Reverse().Select(i => (20000 + i).ToString())), lists["100"].title + " " + lists["100"].ids.Count);
        Check("films as a video playlist", lists["101"].type == "video" && lists["101"].ids.SequenceEqual(new[] { "40001" }));
        Check("what was chosen, a repeat left out and said", lists["102"].title == "Mixed: Up?" && lists["102"].ids.SequenceEqual(new[] { "30001", "30003", "20003" }) && made[2].Note.Contains("1 repeated"), made[2].Note ?? "");
        Check("the one already there wasn't touched", lists["1"].ids.SequenceEqual(new[] { "5" }) && !asked.Any(a => a.EndsWith(" /playlists/1/items") || a == "DELETE /playlists/1"));
        string report = Path.Combine(root, "left.txt");
        var (text, good) = PlaylistRestore.Say(made, report);
        Check("what wasn't found is said, and listed", !good && text.Contains("Restored 3 playlists") && text.Contains("1 not found") && File.ReadAllText(report).Contains("Nothing Like Any"), text);

        Console.WriteLine("  when Plex doesn't do as it's asked");
        var one = new FoundAll(found.Lists.Take(1).ToList(), found.Names);
        dropAfter = 600;
        made = PlaylistRestore.Make(one, p, none);
        Check("fewer taken than asked for is said", made[0].Note == "Plex only took 600 of 700" && !PlaylistRestore.Say(made, report).text.Contains("700 items"), made[0].Note ?? "");
        dropAfter = int.MaxValue; failAdds = 1;
        int had = lists.Count;
        made = PlaylistRestore.Make(one, p, none);
        Check("one that fails part way is taken out again, and only that one", made[0].Problem != null && made[0].Problem.Contains("500") && lists.Count == had && asked[^1] == "DELETE /playlists/104", asked[^1] + " " + made[0].Problem);
        failAdds = 0;
        using (var stop = new CancellationTokenSource()) { stop.Cancel(); made = null; try { made = PlaylistRestore.Make(found, p, stop.Token); } catch (OperationCanceledException) { } Check("cancelled at once: nothing made", lists.Count == had); }

        Console.WriteLine("  files from elsewhere");
        string m3u = Path.Combine(root, "Other Player.m3u8"), junk = Path.Combine(root, "junk.csv");
        File.WriteAllText(m3u, "#EXTM3U\n#EXTINF:64,Number 3 Tune - Artist\nfile:///X:/Music/Artist/Album/003%20Number%203%20Tune.flac\n");
        File.WriteAllText(junk, "colour,size\nred,4\n");
        var read = Matcher.Read(new[] { m3u, junk, Path.Combine(root, "no such.csv") }, none);
        Check("an M3U is read; others say why not", read[0].Title == "Other Player" && read[0].Items == 1 && read[1].Error != null && read[2].Error != null);
        found = PlaylistRestore.Find(read.Take(1).ToList(), p, none);
        Check("and its song found", found.Lists[0].Entries[0].Choice == "20003", found.Lists[0].Entries[0].Method);

        string storm = Path.Combine(root, "storm0");
        Directory.CreateDirectory(storm);
        Env.StormAmpFolder = storm;
        Check("with StormAmp, music is refused here", (Fails(() => PlaylistRestore.Find(read.Take(1).ToList(), p, none)) ?? "").Contains("StormAmp"));
        Check("but film ones aren't", Fails(() => PlaylistRestore.Find(saved.Where(l => l.Type == "video").ToList(), p, none)) == null);
        Env.StormAmpFolder = "none";
        web.Stop();
        Check("Plex not answering is said plainly", (Fails(() => PlaylistRestore.Find(saved, p, none)) ?? "").Contains("isn't answering"));
    }

    static void All(string root)
    {
        var none = CancellationToken.None;
        var p = new Progress();
        MakePlex(root);
        string dest = Path.Combine(root, "backups");
        var s = new Settings { Folder = dest, KeepFull = 2, KeepDatabase = 2 };

        Console.WriteLine("Schedules");
        var tue = new Schedule { Repeat = Repeat.Monthly, Day = DayOfWeek.Tuesday, Minutes = 300 };
        Check("first Tuesday, from 19 December 2026", tue.Next(new DateTime(2026, 12, 19)) == new DateTime(2027, 1, 5, 5, 0, 0));
        Check("the moment itself isn't due again", tue.Next(new DateTime(2027, 1, 5, 5, 0, 0)) == new DateTime(2027, 2, 2, 5, 0, 0));
        Check("weekly, later the same day", new Schedule { Repeat = Repeat.Weekly, Day = DayOfWeek.Saturday, Minutes = 600 }.Next(new DateTime(2026, 12, 19, 9, 0, 0)) == new DateTime(2026, 12, 19, 10, 0, 0));
        Check("off is never", new Schedule().Next(DateTime.Now) == null);

        Console.WriteLine("Databases, with Plex writing");
        Plex.Start();
        Thread.Sleep(1500);
        int pid = PlexPid;
        Check("the stand-in runs", pid != 0);
        var o = BackupJob.Run(Kind.Database, s, p, none);
        string lib = Path.Combine(o.Folder, "Plug-in Support", "Databases", Plex.LibraryDb);
        Check("no warnings (Plex's own SQLite passes it)", o.Info.Warnings.Count == 0, string.Join(" | ", o.Info.Warnings));
        Check("all from one moment", Db.One(lib, "SELECT (SELECT v FROM a)+(SELECT v FROM b)") == "1000000");
        Check("Plex was never stopped", PlexPid == pid && KeepPlex == 1);
        Check("no -wal left beside it, no dated copies", Directory.GetFiles(Path.GetDirectoryName(lib)).Select(Path.GetFileName).All(f => f == Plex.LibraryDb));
        Check("registry settings are there", File.ReadAllText(Path.Combine(o.Folder, Backups.RegFile)).Contains("Stand-in"));

        Console.WriteLine("Everything, with Plex running");
        var f1 = BackupJob.Run(Kind.Full, s, p, none);
        string pms = Path.Combine(f1.Folder, "Plex Media Server");
        Check("no warnings", f1.Info.Warnings.Count == 0, string.Join(" | ", f1.Info.Warnings));
        var want = Directory.GetFiles(Plex.DataFolder, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(Plex.DataFolder, x)).Where(x => !x.EndsWith("-wal") && !x.EndsWith("-shm")).Order().ToList();
        var have = Directory.GetFiles(pms, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(pms, x)).Order().ToList();
        Check("every file is in it", want.SequenceEqual(have), $"{want.Count} / {have.Count}");
        Check("the same contents", want.Where(x => !x.EndsWith(".db")).All(x => File.ReadAllBytes(Path.Combine(Plex.DataFolder, x)).SequenceEqual(File.ReadAllBytes(Path.Combine(pms, x)))));
        Check("empty folders too", Directory.Exists(Path.Combine(pms, "Drivers")));
        var lean = BackupJob.Run(Kind.Full, new Settings { Folder = Path.Combine(root, "lean"), IncludeCache = false, IncludeLogs = false, IncludeDated = false }, p, none).Folder + @"\Plex Media Server";
        Check("what's left out is left out", !Directory.Exists(lean + @"\Cache") && !Directory.Exists(lean + @"\Logs") && !Directory.Exists(lean + @"\Updates") && Directory.GetFiles(lean + @"\Plug-in Support\Databases").Length == 1);

        Console.WriteLine("Problems");
        string epg = Path.Combine(Plex.Databases, "tv.plex.providers.epg.db");
        File.Copy(Path.Combine(Plex.Databases, Plex.LibraryDb + "-2026-12-16"), epg);
        using (var w = new FileStream(epg, FileMode.Open)) { w.Seek(409600, SeekOrigin.Begin); w.Write(new byte[40000]); }
        var ep = BackupJob.Run(Kind.Database, new Settings { Folder = Path.Combine(root, "epg") }, p, none);
        Check("a fault in the TV guide is a note, not a warning", ep.Info.Warnings.Count == 0 && ep.Info.Notes.Count == 1, string.Join(" | ", ep.Info.Warnings));
        Check("and doesn't stop a restore", RestoreJob.Run(Backups.List(Path.Combine(root, "epg"))[0], false, false, p, none).Warning == null);
        File.Delete(epg);
        pid = PlexPid;
        using (new FileStream(Path.Combine(Plex.DataFolder, @"Cache\c.tmp"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var w = BackupJob.Run(Kind.Full, s, p, none);
            Check("a locked file is a warning, not silence", w.Info.Warnings.Count == 1 && w.Info.Warnings[0].Contains("c.tmp"), string.Join(" | ", w.Info.Warnings));
        }
        Check("not inside Plex's folder", BackupJob.WhyNotFolder(Path.Combine(Plex.DataFolder, "x")) != null);
        Check("not a relative path", BackupJob.WhyNotFolder("backups") != null);
        Check("a full drive is refused first", Fails(() => Files.NeedSpace(root, 1L << 55, "a test")) != null);

        Console.WriteLine("Stopping Plex");
        int during = -1; bool ran = true;
        var stopS = new Settings { Folder = dest, StopPlex = true, KeepDatabase = 2, KeepFull = 2 };
        var watch = new Thread(() => { while (during == -1) { if (p.Stage.StartsWith("Copying the databases")) { ran = Plex.IsRunning; during = KeepPlex; } Thread.Sleep(1); } }) { IsBackground = true };
        watch.Start();
        Thread.Sleep(1100);
        var st = BackupJob.Run(Kind.Database, stopS, p, none);
        Check("Keep Plex Running was paused and Plex stopped during the copy", during == 0 && !ran, $"{during} {ran}");
        Check("both are back after", KeepPlex == 1 && PlexPid != 0 && PlexPid != pid);
        Check("a good backup", st.Info.Warnings.Count == 0 && st.Info.PlexStopped, string.Join(" | ", st.Info.Warnings));
        Thread.Sleep(1100);
        using (var c = new CancellationTokenSource())
        {
            var t = new Thread(() => { while (!p.Stage.StartsWith("Copying the databases")) Thread.Sleep(1); c.Cancel(); }) { IsBackground = true };
            t.Start();
            bool cancelled = false;
            try { BackupJob.Run(Kind.Full, stopS, p, c.Token); } catch (OperationCanceledException) { cancelled = true; }
            Check("cancelled: nothing left, Plex and StormAmp's switch back", cancelled && Directory.GetDirectories(dest, "*.partial").Length == 0 && PlexPid != 0 && KeepPlex == 1);
        }
        KeepPlexPause.Begin();
        Check("paused, as if the PC then lost power", KeepPlex == 0);
        KeepPlexPause.End();
        Check("put right at the next start", KeepPlex == 1);
        using (var k = Registry.CurrentUser.CreateSubKey(Env.StormAmpKey)) k.SetValue("KeepPlexRunning", 0, RegistryValueKind.DWord);
        KeepPlexPause.Begin(); KeepPlexPause.End();
        Check("if it was off, it stays off", KeepPlex == 0);
        using (var k = Registry.CurrentUser.CreateSubKey(Env.StormAmpKey)) k.SetValue("KeepPlexRunning", 1, RegistryValueKind.DWord);

        Console.WriteLine("Deleting old ones");
        foreach (var n in new[] { "20-01-07_050000_PlexDBBackup", "2019-01-07_050000_PlexDBBackup", "26-01-06_050000_PlexFullBackup", "My own folder" }) Directory.CreateDirectory(Path.Combine(dest, n, "x"));
        Directory.CreateDirectory(Path.Combine(dest, "26-02-02_050000_PlexFullBackup.partial", "x"));
        for (int i = 0; i < 2; i++) { Thread.Sleep(1100); BackupJob.Run(Kind.Database, s, p, none); }
        var l = Backups.List(dest);
        Check("the newest 2 of ours are kept", l.Count(b => b.Kind == Kind.Database && b.Ours) == 2);
        Check("external ones are listed and never deleted", l.Count(b => !b.Ours) == 3);
        Check("full ones aren't counted with database ones", Directory.Exists(f1.Folder));
        Backups.ClearUnfinished(dest, p);
        Check("an unfinished one is cleared, other folders aren't", Directory.GetDirectories(dest, "*.partial").Length == 0 && Directory.Exists(Path.Combine(dest, "My own folder")));

        string old = Path.Combine(root, "old");
        void Made(string name, bool whole) { string d = Path.Combine(old, name, "Plex Media Server", Plex.DatabasesPart); Directory.CreateDirectory(d); if (whole) File.WriteAllText(Path.Combine(d, Plex.LibraryDb), "x"); }
        foreach (var m in new[] { "04-07", "06-02", "07-07", "08-04", "09-01", "10-06", "11-03" }) Made($"26-{m}_050000_PlexFullBackup", true);
        Made("26-12-01_050000_PlexFullBackup", false);
        Made("26-01-01_050000_PlexDBBackup", true); Made("26-01-01_050000_PlexPreRestoreBackup", true); Made("Holiday photos", true);
        Check("external ones are left alone unless asked", Backups.Extra(old, Kind.Full, 4, false).Count == 0);
        var og = BackupJob.Run(Kind.Full, new Settings { Folder = old, KeepFull = 4, CleanAccess = true }, p, none);
        var left = Directory.GetDirectories(old).Select(Path.GetFileName).Order().ToList();
        Check("when asked: the newest 4 good ones stay (an empty one isn't counted), and everything else there", left.SequenceEqual(new[] { Path.GetFileName(og.Folder),
            "26-12-01_050000_PlexFullBackup", "26-11-03_050000_PlexFullBackup", "26-10-06_050000_PlexFullBackup", "26-09-01_050000_PlexFullBackup", "26-01-01_050000_PlexDBBackup", "26-01-01_050000_PlexPreRestoreBackup", "Holiday photos" }.Order()), string.Join(", ", left));
        Thread.Sleep(1100);      // (a backup's name is the second it began)
        using (new FileStream(Path.Combine(Plex.DataFolder, @"Cache\c.tmp"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            BackupJob.Run(Kind.Full, new Settings { Folder = old, KeepFull = 1, CleanAccess = true }, p, none);
        Check("a backup with warnings cleans up nothing", Directory.GetDirectories(old).Length == left.Count + 1);

        string many = Path.Combine(root, "many");
        for (int i = 1; i <= 3; i++)
            for (int n = 0; n < 3000; n++) { string d = Path.Combine(many, $"26-0{i}-01_050000_PlexFullBackup", (n % 50).ToString()); if (n < 50) Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, $"{n}.txt"), "x"); }
        File.SetAttributes(Path.Combine(many, "26-03-01_050000_PlexFullBackup", "0", "0.txt"), FileAttributes.ReadOnly);
        var cu = new Runner();
        cu.CleanUp(Backups.List(many));
        while (!cu.Progress.Counting) Thread.Sleep(1);
        cu.Cancel();
        Check("cancelling a clean-up shows at once", cu.Cancelling);
        while (cu.Busy != null) Thread.Sleep(10);
        left = Directory.GetDirectories(many).Select(Path.GetFileName).Order().ToList();
        Check("it finishes the one it's on and leaves the rest whole", left.SequenceEqual(new[] { "26-01-01_050000_PlexFullBackup", "26-02-01_050000_PlexFullBackup" }) && left.All(d => Files.Measure(Path.Combine(many, d)).files == 3000), string.Join(", ", left));

        Console.WriteLine("Restoring");
        Plex.Stop();
        Db.One(Path.Combine(Plex.Databases, Plex.LibraryDb), "UPDATE note SET t='second'");
        Plex.Start();
        Thread.Sleep(800);
        BackupItem Item(string path) => Backups.List(dest).First(b => b.Path == path);
        string newestDb = Backups.List(dest).First(b => b.Kind == Kind.Database).Path;
        var r = RestoreJob.Run(Item(newestDb), false, false, p, none);
        string live = Path.Combine(Plex.Databases, Plex.LibraryDb);
        Check("databases: the old contents are back", Db.One(live, "SELECT t FROM note") == "first");
        Check("what was there is kept", Db.One(Path.Combine(r.KeptOld, Plex.LibraryDb), "SELECT t FROM note") == "second");
        Check("Plex is running again", PlexPid != 0 && KeepPlex == 1);
        Check("the backup wasn't changed by it", Directory.GetFiles(Path.Combine(newestDb, Plex.DatabasesPart)).Length == 1);
        Thread.Sleep(1100);
        var after = BackupJob.Run(Kind.Full, new Settings { Folder = Path.Combine(root, "after") }, p, none);
        Check("what a restore keeps isn't backed up again", !Directory.EnumerateDirectories(after.Folder, "*before-restore*", SearchOption.AllDirectories).Any());

        File.WriteAllText(Path.Combine(Plex.DataFolder, "new.txt"), "since");
        using (var k = Registry.CurrentUser.CreateSubKey(Env.PlexKey)) k.SetValue("FriendlyName", "Changed");
        var e = RestoreJob.Run(Item(f1.Folder), true, true, p, none);
        using (var k = Registry.CurrentUser.OpenSubKey(Env.PlexKey)) Check("everything: files and registry are back", !File.Exists(Path.Combine(Plex.DataFolder, "new.txt")) && File.Exists(Path.Combine(Plex.DataFolder, @"Cache\c.tmp")) && (string)k.GetValue("FriendlyName") == "Stand-in" && e.Warning == null, e.Warning ?? "");
        Check("what was there is kept", File.Exists(Path.Combine(e.KeptOld, "new.txt")));
        // one in the external layout, copied with Plex running: the -wal beside it
        string acc = Path.Combine(dest, "26-03-03_050000_PlexDBBackup", Plex.DatabasesPart);
        Directory.CreateDirectory(acc);
        File.Copy(Path.Combine(newestDb, Plex.DatabasesPart, Plex.LibraryDb), Path.Combine(acc, Plex.LibraryDb));
        r = RestoreJob.Run(Item(Path.Combine(dest, "26-03-03_050000_PlexDBBackup")), false, false, p, none);
        Check("one made externally restores", Db.One(live, "SELECT t FROM note") == "first");
        using (var w = new FileStream(Path.Combine(acc, Plex.LibraryDb), FileMode.Open)) { w.Seek(40960, SeekOrigin.Begin); w.Write(new byte[400000].Select((_, i) => (byte)(i * 7)).ToArray()); }
        int before = PlexPid;
        string why = Fails(() => RestoreJob.Run(Item(Path.Combine(dest, "26-03-03_050000_PlexDBBackup")), false, false, p, none));
        Check("a damaged one is refused, Plex untouched", why != null && why.Contains("damaged") && PlexPid == before && Db.One(live, "SELECT t FROM note") == "first", why ?? "restored it!");
        r = RestoreJob.Run(Item(Path.Combine(dest, "26-03-03_050000_PlexDBBackup")), false, false, p, none, true);
        Check("unless asked to go ahead anyway", r.Warning != null && r.Warning.Contains("as you asked"));
        Plex.Stop(); Directory.Delete(Plex.Databases, true); Directory.Move(r.KeptOld, Plex.Databases); Plex.Start();
        Check("no working copy left", !Directory.Exists(Plex.Databases + ".restoring"));
        using (new FileStream(Path.Combine(Plex.Databases, "held.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
            why = Fails(() => RestoreJob.Run(Item(newestDb), false, false, p, none));
        Check("in use by something else: says so, all as it was", why != null && why.Contains("in use") && File.Exists(live) && PlexPid != 0 && KeepPlex == 1, why ?? "");

        Console.WriteLine("Playlists");
        using var web = new HttpListener();
        web.Prefixes.Add("http://localhost:18732/");
        web.Start();
        string seen = null;
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var c = web.GetContext();
                    seen = c.Request.Headers["X-Plex-Token"];
                    int at = int.Parse(c.Request.Headers["X-Plex-Container-Start"]);
                    string body = c.Request.Url.AbsolutePath switch
                    {
                        "/playlists" => "{\"MediaContainer\":{\"totalSize\":3,\"Metadata\":[{\"ratingKey\":\"1\",\"title\":\"Road: Trip?\"},{\"ratingKey\":\"2\",\"title\":\"Road Trip\",\"playlistType\":\"video\"},{\"ratingKey\":\"3\",\"title\":\"Empty\"}]}}",
                        "/playlists/1/items" => "{\"MediaContainer\":{\"totalSize\":700,\"Metadata\":[" + string.Join(",", Enumerable.Range(at, Math.Min(500, 700 - at)).Select(i => $"{{\"ratingKey\":\"{i}\",\"playlistItemID\":{i + 9000},\"title\":\"Söng, \\\"{i}\\\"\",\"type\":\"track\",\"duration\":61000,\"grandparentTitle\":\"Artist\",\"Media\":[{{\"Part\":[{{\"file\":\"E:\\\\Music\\\\{i}, live.flac\"}}]}}]}}")) + "]}}",
                        "/playlists/2/items" => "{\"MediaContainer\":{\"totalSize\":1,\"Metadata\":[{\"ratingKey\":\"5\",\"title\":\"Film\",\"type\":\"movie\",\"Media\":[{\"Part\":[{\"file\":\"F:\\\\f.mkv\"}]}]}]}}",
                        _ => "{\"MediaContainer\":{\"totalSize\":0}}"
                    };
                    var b = Encoding.UTF8.GetBytes(body);
                    c.Response.OutputStream.Write(b);
                    c.Response.Close();
                }
            }
            catch { }
        }) { IsBackground = true }.Start();
        Env.PlexUrl = "http://localhost:18732";
        var pl = PlaylistJob.Run(s, p, none);
        var files = Directory.GetFiles(pl.Folder).Select(Path.GetFileName).Order().ToList();
        Check("a CSV and M3U8 each, same names kept apart, empty ones not", files.SequenceEqual(new[] { "Road Trip (2).csv", "Road Trip (2).m3u8", "Road Trip.csv", "Road Trip.m3u8", "backup-info.json" }.Order()), string.Join(", ", files));
        var csv = File.ReadAllLines(Path.Combine(pl.Folder, "Road Trip.csv"));
        Check("all 700, over two pages, commas and quotes safe", csv.Length == 701 && csv[700] == "9699,699,\"Söng, \"\"699\"\"\",track,61000,\"E:\\Music\\699, live.flac\"", csv[^1]);
        Check("the sign-in is never in a file or the log", seen == "not-a-real-token" && !Log.Tail().Contains("not-a-real") && !Directory.GetFiles(pl.Folder).Any(f => File.ReadAllText(f).Contains("not-a-real")));
        File.Copy(Path.Combine(pl.Folder, "Road Trip.csv"), Path.Combine(root, "sample.csv"));
        Console.WriteLine("Playlists: where, what as, and which");
        {
            Env.Matching ??= Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\dist\matching"));
            string main = Path.Combine(root, "pmain"), own = Path.Combine(root, "pown");
            string Got(Outcome o) => string.Join(",", Directory.GetFiles(o.Folder).Select(Path.GetFileName).Where(n => n != Backups.InfoFile).Order());
            Directory.CreateDirectory(Path.Combine(main, "26-01-01_040000_PlexPlaylistBackup"));            // (not this app's)
            var c = new Settings { Folder = main, KeepPlaylists = 2 };
            var first = PlaylistJob.Run(c, p, none);
            Check("as it was: in the main folder, both kinds of file", Path.GetDirectoryName(first.Folder) == main && Got(first) == "Road Trip (2).csv,Road Trip (2).m3u8,Road Trip.csv,Road Trip.m3u8", Got(first));
            c.PlaylistFolder = own + @"\"; c.PlaylistM3u = false; c.PlaylistPicks = new() { ["1"] = false };
            Thread.Sleep(1100);
            var second = PlaylistJob.Run(c, p, none);
            Check("a folder of its own, CSV only, one left out, the rest still in", Path.GetDirectoryName(second.Folder) == own && Got(second) == "Road Trip.csv" && second.Info.Playlists[0].Items == 1, Got(second));
            Check("those in both folders are listed, each once", Backups.List(c).Count == 3 && Backups.List(new Settings { Folder = main, PlaylistFolder = main.ToUpper() + @"\" }).Count == 2);
            c.PlaylistCsv = false; c.PlaylistM3u = true; c.PlaylistNew = false; c.PlaylistPicks = new() { ["2"] = true };
            Thread.Sleep(1100);
            var third = PlaylistJob.Run(c, p, none);
            Check("M3U8 only, just the one chosen", Got(third) == "Road Trip.m3u8", Got(third));
            Check("the number kept counts both folders; others' are left", !Directory.Exists(first.Folder) && Directory.Exists(second.Folder) && Directory.Exists(Path.Combine(main, "26-01-01_040000_PlexPlaylistBackup")));
            var back = PlaylistRestore.In(Backups.List(c).First(b => b.Path == third.Folder), none);
            Check("an M3U8-only one can be restored from, its kind known", back.Count == 1 && back[0].Type == "video" && back[0].Title == "Road Trip" && back[0].Items == 1 && back[0].Error == null, string.Join("|", back.Select(l => $"{l.Type},{l.Title},{l.Items},{l.Error}")));
            c.PlaylistPicks = new() { ["77"] = true };
            Check("none of those chosen there: said", (Fails(() => PlaylistJob.Run(c, p, none)) ?? "").Contains("None of the playlists chosen"));
            c.PlaylistM3u = false;
            Check("neither kind of file: said", (Fails(() => PlaylistJob.Run(c, p, none)) ?? "").Contains("Neither"));
            Check("nothing half made", Directory.GetDirectories(own, "*.partial").Length == 0);
            Directory.CreateDirectory(Path.Combine(own, "26-02-01_050000_PlexFullBackup"));
            Check("a full backup in the playlist folder is never counted or listed", Backups.List(c).All(b => b.Kind == Kind.Playlists) && Backups.Extra(c.Folders(Kind.Full), Kind.Full, 0, true).Count == 0);
            var oldSettings = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"Folder\":\"X\"}");
            Check("settings from before: everything, both kinds, one folder", oldSettings.Wants("1") && oldSettings.PlaylistCsv && oldSettings.PlaylistM3u && oldSettings.Folders(Kind.Playlists).SequenceEqual(new[] { "X" }));
        }
        web.Stop();
        Check("Plex not answering is said plainly", (Fails(() => PlaylistJob.Run(s, p, none)) ?? "").Contains("isn't answering"));

        RestoringPlaylists(root);

        Console.WriteLine("StormAmp");
        string storm = Path.Combine(root, "storm"), sd = Path.Combine(root, "stormdata");
        Directory.CreateDirectory(storm); Directory.CreateDirectory(sd);
        File.WriteAllText(Path.Combine(storm, "data-folder.txt"), sd, new UTF8Encoding(true));
        Env.StormAmpFolder = storm;
        Check("with it, playlists are refused here", Fails(() => PlaylistJob.Run(s, p, none)) != null);
        Check("no backups yet is said", !StormAmp.Report(storm).good);
        void J(double ago, string ok) => File.WriteAllText(Path.Combine(sd, "playlistbackups.json"), $"{{\"people\":{{\"owner\":{{\"at\":{DateTimeOffset.Now.AddDays(-ago).ToUnixTimeSeconds()}.5,\"name\":\"Me\",\"ok\":{ok},\"playlists\":22}}}}}}");
        J(0.1, "true"); Check("recent and good", StormAmp.Report(storm).good && StormAmp.Report(storm).text.Contains("22 playlists"));
        J(9, "true"); Check("stopped happening", !StormAmp.Report(storm).good);
        J(0.1, "false"); Check("failed", !StormAmp.Report(storm).good);

        Console.WriteLine("The runner");
        var run = new Runner { Began = DateTime.Now.AddHours(-1) };
        Check("nothing's due before it's set up", Enum.GetValues<Kind>().All(k => run.Next(k) == null));
        run.SaveSettings(new Settings { Folder = dest, Full = new(), Database = new() { Repeat = Repeat.Daily, Minutes = 300 } });
        Check("saving doesn't start one at once", run.Next(Kind.Database) > DateTime.Now);
        Check("playlists aren't scheduled with StormAmp here", run.Next(Kind.Playlists) == null);
        Env.StormAmpFolder = "none";
        Check("and are again without it", run.Next(Kind.Playlists) > DateTime.Now);
        run.State.Database.Since = DateTime.Now.AddDays(-3);
        Check("missed while off: due now, once", run.Next(Kind.Database) < DateTime.Now);
        run.Tick(DateTime.Now);
        while (run.Busy != null) Thread.Sleep(50);
        Check("it ran, and the next is ahead", run.State.Database.Ok && run.Next(Kind.Database) > DateTime.Now, run.State.Database.Message);
        string was = Env.PlexData;
        Env.PlexData = Path.Combine(root, "nowhere");
        run.State.Database.Since = DateTime.Now.AddDays(-3);
        string told = null;
        run.Told += (t, x, g) => told = t + ": " + x;
        run.Tick(DateTime.Now);
        while (run.Busy != null) Thread.Sleep(50);
        Check("a failed one is said, and tried again in an hour", told != null && told.Contains("failed") && run.State.Database.RetryAt is DateTime ra && ra > DateTime.Now.AddMinutes(50) && run.Next(Kind.Database) <= ra, told ?? "");
        Env.PlexData = was;
        var again = new Runner();
        Check("settings and state are remembered", again.Settings.Folder == dest && again.State.Database.RetryAt != null);
        KeepingPlex();
        Plex.Stop();
    }

    static void KeepingPlex()
    {
        Console.WriteLine("Keep Plex Running");
        bool on = false, updating = false, storm = false;
        var k = new KeepAlive(() => on) { Updating = () => updating, StormAmpDoes = () => storm };
        var t = DateTime.Now;
        bool Twice() { t = t.AddMinutes(10); bool a = k.Check(t); return k.Check(t = t.AddSeconds(30)) && !a; }
        Plex.Start(); Thread.Sleep(500); on = true;
        int pid = PlexPid;
        Check("running: left alone", pid != 0 && !Twice() && PlexPid == pid);
        Plex.Stop(); on = false;
        Check("off: not started", !Twice() && PlexPid == 0);
        on = true; updating = true; Check("being updated: left alone", !Twice() && PlexPid == 0); updating = false;
        storm = true; Check("StormAmp's doing it: left to it", !Twice() && PlexPid == 0); storm = false;
        KeepPlexPause.Begin(); Check("never while Plex has to stay stopped", !Twice() && PlexPid == 0); KeepPlexPause.End();
        Check("missing twice: started", Twice() && Plex.IsRunning);
        Plex.Stop();
        Check("one that won't stay up isn't started over and over", !k.Check(t = t.AddSeconds(30)) && !k.Check(t = t.AddSeconds(30)) && !k.Check(t = t.AddMinutes(3)) && PlexPid == 0);
        Check("but is after five minutes", k.Check(t.AddMinutes(2)) && Plex.IsRunning);
        string exe = Env.PlexExe;
        Plex.Stop(); Env.PlexExe = Path.Combine(Path.GetDirectoryName(exe), "Not There.exe");
        Check("not installed there: nothing happens", !Twice());
        Env.PlexExe = exe;
        k = new KeepAlive(() => on) { Updating = () => false, StormAmpDoes = () => false };
        t = DateTime.Now;
        Check("just signed in: Plex's own start goes first", !k.Check(t) && !k.Check(t = t.AddSeconds(30)) && !k.Check(t = t.AddSeconds(60)) && PlexPid == 0);
        Check("and is started once that's had two minutes", k.Check(t.AddSeconds(40)) && Plex.IsRunning);
        Plex.Stop();
        bool before = KeepAlive.StormAmpIsHere;
        using (new Mutex(false, @"Local\" + Env.StormAmpKeeper)) Check("StormAmp's tray icon is seen while it's there", !before && KeepAlive.StormAmpIsHere);
        Check("and not after", !KeepAlive.StormAmpIsHere);

        // the real watcher, quickly, against something that keeps holding and letting go
        var fast = new KeepAlive(() => on) { Updating = () => false, StormAmpDoes = () => false, Every = TimeSpan.FromMilliseconds(40), Gap = TimeSpan.Zero, Wait = TimeSpan.Zero };
        fast.Watch();
        int bad = 0, up = 0;
        for (int i = 0; i < 12; i++)
        {
            for (int n = 0; n < 60 && !Plex.IsRunning; n++) Thread.Sleep(50);
            if (Plex.IsRunning) up++;
            KeepPlexPause.Begin(); foreach (var x in Process.GetProcessesByName("Plex Media Server")) try { if (x.MainModule.FileName == Env.PlexExe) { x.Kill(); x.WaitForExit(); } } catch (Exception) { }
            for (int n = 0; n < 8; n++) { if (Plex.IsRunning) bad++; Thread.Sleep(50); }
            KeepPlexPause.End();
        }
        Check("the watcher: back every time, and never while held", up == 12 && bad == 0, $"{up} {bad}");
        on = false; Thread.Sleep(300);
    }
}

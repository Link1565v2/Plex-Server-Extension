using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PlexBackupApp;

/// <summary>Written into each backup this app makes (backup-info.json). Only a backup that has one is ever deleted to
/// make room, unless cleaning up external backups is on in Settings.</summary>
public class BackupInfo
{
    public string App { get; set; } = "Plex Server Extension";
    public Kind Kind { get; set; }
    public DateTime Started { get; set; }
    public DateTime Finished { get; set; }
    public string Computer { get; set; } = Environment.MachineName;
    public bool PlexStopped { get; set; }
    public long Files { get; set; }
    public long Bytes { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<SavedPlaylist> Playlists { get; set; } = new();
    public List<string> Notes { get; set; } = new();     // worth knowing, but the backup is good
}

public record BackupItem(string Path, Kind Kind, DateTime When, BackupInfo Info)
{
    public bool Ours => Info != null;
    /// <summary>Made by this app on this computer: another computer's, in a folder they share, are never counted or cleaned up.</summary>
    public bool Here => Ours && string.Equals(Info.Computer ?? Environment.MachineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    public string Status => Info == null ? "Made by external method" : (Info.Warnings.Count == 0 ? "Good" : "Finished with warnings") + (Here ? "" : $" (made on {Info.Computer})");
}

public record Outcome(string Folder, BackupInfo Info);

/// <summary>The backups in the folder. Names are the same as external ones: yy-mm-dd_HHmmss_PlexFullBackup and so on.</summary>
public static class Backups
{
    public const string InfoFile = "backup-info.json", RegFile = "PlexRegistryBackup.reg", Partial = ".partial", Deleting = ".deleting", MakerFile = "being-made-by.txt";

    /// <summary>Says which computer is making an unfinished backup, so another one sharing the folder leaves it alone.</summary>
    public static void Mark(string partial) => File.WriteAllText(Path.Combine(partial, MakerFile), Environment.MachineName);
    public static void Unmark(string partial) => File.Delete(Path.Combine(partial, MakerFile));

    /// <summary>An unfinished or half-deleted one that another computer is in the middle of.</summary>
    static bool Elsewhere(string leftover)
    {
        try
        {
            string maker = Path.Combine(leftover, MakerFile), info = Path.Combine(leftover, InfoFile);
            string by = File.Exists(maker) ? File.ReadAllText(maker).Trim() : File.Exists(info) ? Store.Read<BackupInfo>(info)?.Computer : null;
            return !string.IsNullOrEmpty(by) && !string.Equals(by, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return false; }
    }
    static readonly Regex Name = new(@"^(\d{2}|\d{4})-(\d{2})-(\d{2})_(\d{6})_Plex(Full|DB|Playlist)Backup$", RegexOptions.IgnoreCase);
    static readonly Regex Leftover = new(@"^(\d{2}|\d{4})-\d{2}-\d{2}_\d{6}_Plex(Full|DB|Playlist)Backup\.(partial|deleting)$", RegexOptions.IgnoreCase);

    public static string NewName(Kind k, DateTime t) =>
        t.ToString("yy-MM-dd_HHmmss", CultureInfo.InvariantCulture) + k switch { Kind.Full => "_PlexFullBackup", Kind.Database => "_PlexDBBackup", _ => "_PlexPlaylistBackup" };

    public static List<BackupItem> List(string folder)
    {
        var all = new List<BackupItem>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return all;
        foreach (var d in Directory.GetDirectories(folder))
        {
            var m = Name.Match(Path.GetFileName(d));
            if (!m.Success) continue;
            string y = m.Groups[1].Value;
            if (!DateTime.TryParseExact((y.Length == 2 ? "20" + y : y) + m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value, "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
            var kind = m.Groups[5].Value.ToLowerInvariant() switch { "full" => Kind.Full, "db" => Kind.Database, _ => Kind.Playlists };
            BackupInfo info = null;
            string f = Path.Combine(d, InfoFile);
            try { if (File.Exists(f)) info = Store.Read<BackupInfo>(f); } catch { }
            all.Add(new BackupItem(d, kind, when, info));
        }
        return all.OrderByDescending(b => b.When).ToList();
    }

    /// <summary>All of them, wherever Settings has them.</summary>
    public static List<BackupItem> List(Settings s) =>
        Enum.GetValues<Kind>().SelectMany(k => s.Folders(k).SelectMany(List).Where(b => b.Kind == k)).OrderByDescending(b => b.When).ToList();

    /// <summary>What goes to keep the newest `keep` good backups of a kind. One with warnings, or an external one with no
    /// library in it, is never counted as good, so it never pushes a good one out. External ones are only counted,
    /// and only go, when `access` is on. One this app made on another computer is never counted and never goes.</summary>
    public static List<BackupItem> Extra(string folder, Kind kind, int keep, bool access) => Extra(new[] { folder }, kind, keep, access);

    public static List<BackupItem> Extra(string[] folders, Kind kind, int keep, bool access)
    {
        var extra = new List<BackupItem>();
        int good = 0;
        foreach (var b in folders.SelectMany(List).Where(b => b.Kind == kind && (b.Ours ? b.Here : access)).OrderByDescending(b => b.When))
        {
            if (good >= keep) extra.Add(b);
            else if (b.Ours ? b.Info.Warnings.Count == 0 : kind != Kind.Playlists && RestoreJob.Source(b, kind == Kind.Full) != null) good++;
        }
        return extra;
    }

    public static void Prune(string[] folders, Kind kind, int keep, bool access, Progress p, CancellationToken ct)
    {
        if (keep >= 1) DeleteAll(Extra(folders, kind, keep, access), $"to keep the newest {keep}", p, ct);
    }

    /// <summary>One after another. Cancelled, it stops before the next: one that's begun is finished, as what's left of it is
    /// no use to anyone. How many couldn't be deleted.</summary>
    public static int DeleteAll(List<BackupItem> items, string why, Progress p, CancellationToken ct)
    {
        int failed = 0;
        for (int i = 0; i < items.Count; i++)
        {
            string name = Path.GetFileName(items[i].Path);
            if (ct.IsCancellationRequested) { Log.Write($"Cancelled: {items.Count - i} old backup{(items.Count - i == 1 ? "" : "s")} not deleted"); break; }
            try { Delete(items[i].Path, p, $"Deleting {name} ({i + 1} of {items.Count})…"); Log.Write($"Deleted an old backup {why}: {name}"); }
            catch (Exception e) { failed++; Log.Write($"An old backup couldn't be deleted: {name}: {e.Message}"); }
        }
        return failed;
    }

    /// <summary>Renamed first, so one that's only half deleted never looks like a whole backup.</summary>
    public static void Delete(string path, Progress p, string stage)
    {
        p.Start(stage);
        string gone = path;
        if (!path.EndsWith(Partial) && !path.EndsWith(Deleting)) Directory.Move(path, gone = path + Deleting);
        // (a junction or link inside it is taken away as a link: what it points at is never gone into)
        var files = new DirectoryInfo(gone).EnumerateFiles("*", Files.NoLinks).Select(f => (f.FullName, f.IsReadOnly)).ToList();
        p.Start(stage, files.Count, true);
        // (any that won't go now are tried again, and named, by the last line)
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
        {
            try
            {
                if (f.IsReadOnly) File.SetAttributes(f.FullName, FileAttributes.Normal);
                File.Delete(f.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            p.Add(1);
        });
        try { Directory.Delete(gone, true); }
        catch (UnauthorizedAccessException)
        {
            // (.NET says a junction couldn't be taken away even when it was: so look, and try once more without them)
            if (!Directory.Exists(gone)) return;
            Unlink(new DirectoryInfo(gone));
            Directory.Delete(gone, true);
        }
    }

    /// <summary>Takes away the links to other folders inside this one: the links themselves, not what they point at.</summary>
    static void Unlink(DirectoryInfo d)
    {
        foreach (var sub in d.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0 }))
            if (sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) sub.Delete();
            else Unlink(sub);
    }

    /// <summary>What a backup cut short (a power cut, say) left behind.</summary>
    public static void ClearUnfinished(string folder, Progress p)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        foreach (var d in Directory.GetDirectories(folder).Where(d => Leftover.IsMatch(Path.GetFileName(d))))
        {
            if (Elsewhere(d)) continue;
            try { Delete(d, p, "Clearing an unfinished backup…"); Log.Write("Cleared an unfinished backup: " + Path.GetFileName(d)); }
            catch (Exception e) { Log.Write($"An unfinished backup couldn't be cleared: {Path.GetFileName(d)}: {e.Message}"); }
        }
    }
}

/// <summary>Copying folders, checked file by file.</summary>
public static class Files
{
    public static bool Same(string a, string b)
    {
        static string Full(string p) { try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)); } catch (Exception) { return p; } }
        return string.Equals(Full(a ?? ""), Full(b ?? ""), StringComparison.OrdinalIgnoreCase);
    }

    public static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
    public static readonly EnumerationOptions NoLinks = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    public record Entry(string Rel, long Length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDiskFreeSpaceEx(string dir, out ulong free, out ulong total, out ulong totalFree);

    public static (long free, long total) Space(string folder) => GetDiskFreeSpaceEx(folder, out ulong free, out ulong total, out _) ? ((long)free, (long)total) : (0, 0);

    public static void NeedSpace(string folder, long bytes, string what)
    {
        long need = bytes + bytes / 50 + (500L << 20);
        if (!GetDiskFreeSpaceEx(folder, out ulong free, out _, out _)) return;
        if (free < (ulong)need) throw new BackupException($"Not enough room for {what}: it needs about {Text.Size(need)}, and {Path.GetPathRoot(folder)} has {Text.Size((long)free)} free.");
    }

    static bool DiskFull(Exception e) => (e.HResult & 0xFFFF) is 112 or 39;

    static bool Reachable(string folder) { try { return Directory.Exists(folder); } catch (Exception) { return false; } }

    /// <summary>Plex tidies a few files away while it's copied (cache, logs). More than that, and its folder has probably
    /// gone part way through: a drive dropped, or a junction's other end.</summary>
    public static bool TooManyGone(int gone, int of) => gone > Math.Max(20, of / 100);

    /// <summary>One file. A file in use is read too (Plex's logs, say). True: copied; false: it went away meanwhile.</summary>
    static bool CopyOne(string from, string to, Progress p, CancellationToken ct, out long length)
    {
        length = 0;
        for (int go = 1; ; go++)
        {
            long added = 0;
            try
            {
                using (var r = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                using (var w = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1))
                {
                    var buf = new byte[(int)Math.Clamp(r.Length, 4096, 1 << 20)];
                    int n;
                    while ((n = r.Read(buf)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        w.Write(buf, 0, n);
                        added += n;
                        p.Add(n);
                    }
                }
                File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
                if (new FileInfo(to).Length != added) throw new IOException("the copy isn't the same size");
                length = added;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                p.Add(-added);
                if (!File.Exists(from))
                {
                    try { File.Delete(to); } catch { }
                    return false;
                }
                if (go == 3 || DiskFull(e)) throw;
                if (ct.WaitHandle.WaitOne(1000)) ct.ThrowIfCancellationRequested();
            }
        }
    }

    /// <summary>Copies these files. What couldn't be copied comes back in words; what went away meanwhile is counted.</summary>
    public static (long files, long bytes, int gone, List<string> failed) Copy(string from, string to, IReadOnlyCollection<Entry> list, Progress p, CancellationToken ct)
    {
        long files = 0, bytes = 0;
        int gone = 0;
        var failed = new ConcurrentBag<string>();
        Directory.CreateDirectory(to);
        foreach (var d in list.Select(e => Path.GetDirectoryName(e.Rel)).Distinct()) Directory.CreateDirectory(Path.Combine(to, d));
        try
        {
            Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, e =>
            {
                try
                {
                    if (CopyOne(Path.Combine(from, e.Rel), Path.Combine(to, e.Rel), p, ct, out long n))
                    {
                        Interlocked.Increment(ref files);
                        Interlocked.Add(ref bytes, n);
                    }
                    else Interlocked.Increment(ref gone);
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                {
                    if (DiskFull(x)) throw new BackupException("The drive filled up part way through.");
                    // (a drive or share that's dropped: not tried again for every file still to go)
                    if (!Reachable(to)) throw new BackupException($"{to} can't be reached any more (has its drive or share gone?), so the copy stopped.");
                    failed.Add($"{e.Rel}: {x.Message}");
                }
            });
        }
        catch (AggregateException x)
        {
            var all = x.Flatten().InnerExceptions;
            throw all.OfType<BackupException>().FirstOrDefault() ?? all[0];
        }
        return (files, bytes, gone, failed.OrderBy(s => s).ToList());
    }

    public static (long files, long bytes) Measure(string folder)
    {
        long n = 0, b = 0;
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", Everything)) { n++; b += f.Length; }
        return (n, b);
    }
}

public static class BackupJob
{
    static readonly Regex Dated = new(@"\.db-\d{4}-\d{2}-\d{2}$", RegexOptions.IgnoreCase);
    static readonly Regex OwnLeftovers = new(@"\.(before-restore-\d{6}-\d{6}|restoring)(\\|$)", RegexOptions.IgnoreCase);
    static readonly string[] Cache = { @"Cache\", @"Updates\" }, Logs = { @"Logs\", @"Crash Reports\" };

    static bool Inside(string path, string folder) =>
        (Path.GetFullPath(path).TrimEnd('\\') + "\\").StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why this can't be the backup folder, or null.</summary>
    public static string WhyNotFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "Choose a folder for the backups.";
        if (!Path.IsPathFullyQualified(folder)) return @"Use a full path, such as D:\Backups\Plex or \\nas\backups\plex.";
        if (Inside(folder, Plex.DataFolder)) return "The backups can't go inside Plex's own data folder.";
        try
        {
            Directory.CreateDirectory(folder);
            string t = Path.Combine(folder, $".plexbackup-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(t, "");
            File.Delete(t);
            return null;
        }
        catch (Exception e) { return "That folder can't be written to: " + e.Message; }
    }

    public static Outcome Run(Kind kind, Settings s, Progress p, CancellationToken ct)
    {
        if (WhyNotFolder(s.Folder) is string why) throw new BackupException(why);
        if (!Plex.Found) throw new BackupException($"Plex's library database isn't in {Plex.Databases}.");
        bool full = kind == Kind.Full;
        string from = full ? Plex.DataFolder : Plex.Databases;

        p.Start("Looking at Plex's files…");
        var info = new BackupInfo { Kind = kind, Started = DateTime.Now };
        var (plain, dbs, dirs) = Scan(from, full, s, ct);
        long total = plain.Sum(e => e.Length) + dbs.Sum(e => e.Length);
        Files.NeedSpace(s.Folder, total, full ? "a full backup" : "a database backup");

        string final = Path.Combine(s.Folder, Backups.NewName(kind, info.Started)), partial = final + Backups.Partial;
        // (the same places as external backups)
        string to = Path.Combine(partial, full ? "Plex Media Server" : Plex.DatabasesPart);
        bool wasRunning = false, stopped = false;
        try
        {
            Directory.CreateDirectory(to);
            Backups.Mark(partial);
            try { Plex.ExportRegistry(Path.Combine(partial, Backups.RegFile)); }
            catch (BackupException e) { info.Warnings.Add(e.Message); }

            try
            {
                if (s.StopPlex)
                {
                    p.Start("Stopping Plex…");
                    wasRunning = Plex.IsRunning;
                    stopped = true;
                    if (wasRunning) PlexStopped.Begin();
                    KeepPlexPause.Begin();
                    Plex.Stop();
                    info.PlexStopped = true;
                    // (some files change or go as Plex closes)
                    (plain, dbs, dirs) = Scan(from, full, s, ct);
                    total = plain.Sum(e => e.Length) + dbs.Sum(e => e.Length);
                }

                p.Start("Copying the databases…", total);
                foreach (var d in dirs) Directory.CreateDirectory(Path.Combine(to, d));
                foreach (var e in dbs) Sqlite.Snapshot(Path.Combine(from, e.Rel), Path.Combine(to, e.Rel), p.Add, ct);
                if (full) p.Stage = "Copying Plex's data folder…";
                var (_, _, gone, failed) = Files.Copy(from, to, plain, p, ct);
                if (gone > 0) Log.Write($"{gone} file{(gone == 1 ? "" : "s")} went away while being copied, so not in the backup (Plex tidies its own cache and logs)");
                if (Files.TooManyGone(gone, plain.Count) || gone > 0 && !Plex.Found)
                    info.Warnings.Add($"{gone:N0} of {plain.Count:N0} files went away while being copied, more than Plex tidies by itself, so this backup isn't whole. Is all of Plex's data folder still there ({from})?");
                if (failed.Count > 0)
                {
                    foreach (var f in failed.Take(50)) Log.Write("Not copied: " + f);
                    info.Warnings.Add($"{failed.Count} file{(failed.Count == 1 ? "" : "s")} couldn't be copied (see the Activity tab), first: {failed[0]}");
                }
            }
            finally
            {
                if (stopped)
                {
                    p.Start("Starting Plex again…");
                    if (wasRunning)
                        try { Plex.Start(); }
                        catch (Exception e) { info.Warnings.Add("Plex couldn't be started again: " + e.Message); Log.Write("Plex couldn't be started again: " + e.Message); }
                    PlexStopped.End();
                    KeepPlexPause.End();
                }
            }

            p.Start("Checking the databases…");
            foreach (var e in dbs)
            {
                ct.ThrowIfCancellationRequested();
                string bad = Plex.CheckDatabase(Path.Combine(to, e.Rel), ct);
                if (bad == null) continue;
                string name = Path.GetFileName(e.Rel);
                (Plex.IsLibrary(name) ? info.Warnings : info.Notes).Add(bad[0] == '?' ? $"{name} wasn't checked: {bad[1..]}" : $"{name} has a fault, probably in Plex's own copy too: {bad}");
            }
            (info.Files, info.Bytes) = Files.Measure(to);
            info.Finished = DateTime.Now;
            Store.SaveTo(Path.Combine(partial, Backups.InfoFile), info);
            Backups.Unmark(partial);
            Directory.Move(partial, final);
        }
        catch
        {
            p.Start("Clearing up…");
            try { if (Directory.Exists(partial)) Backups.Delete(partial, p, "Clearing up the unfinished backup…"); }
            catch (Exception e) { Log.Write("The unfinished backup couldn't be cleared yet: " + e.Message); }
            throw;
        }
        if (info.Warnings.Count == 0)
        {
            p.Start("Deleting old backups…");
            Backups.Prune(s.Folders(kind), kind, s.Keep(kind), s.CleanAccess, p, ct);
        }
        return new Outcome(final, info);
    }

    static (List<Files.Entry> plain, List<Files.Entry> dbs, List<string> dirs) Scan(string from, bool full, Settings s, CancellationToken ct)
    {
        var all = new List<Files.Entry>();
        var dirs = new List<string>();
        foreach (var i in new DirectoryInfo(from).EnumerateFileSystemInfos("*", Files.Everything))
        {
            ct.ThrowIfCancellationRequested();
            string rel = Path.GetRelativePath(from, i.FullName);
            if (OwnLeftovers.IsMatch(rel)) continue;
            bool In(string[] tops) => tops.Any(c => (rel + "\\").StartsWith(c, StringComparison.OrdinalIgnoreCase));
            if (full && (!s.IncludeCache && In(Cache) || !s.IncludeLogs && In(Logs))) continue;
            if (i is DirectoryInfo) { dirs.Add(rel); continue; }
            // (Plex's own dated copies: in a full backup if wanted, never in a database one, which is a newer copy of the same)
            if (Dated.IsMatch(rel) && !(full && s.IncludeDated)) continue;
            try { all.Add(new Files.Entry(rel, ((FileInfo)i).Length)); } catch (FileNotFoundException) { }
        }
        var dbs = all.Where(e => e.Rel.EndsWith(".db", StringComparison.OrdinalIgnoreCase) && Sqlite.IsDatabase(Path.Combine(from, e.Rel))).ToList();
        // (a database's -wal, -shm and -journal are already in its copy: an older one beside it would damage it)
        var skip = dbs.SelectMany(d => new[] { "", "-wal", "-shm", "-journal" }.Select(x => d.Rel + x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (all.Where(e => !skip.Contains(e.Rel)).ToList(), dbs, dirs);
    }
}

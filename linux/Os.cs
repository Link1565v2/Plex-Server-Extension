using System.Runtime.InteropServices;

namespace PlexBackupApp;

/// <summary>What the shared code asks of Linux: the same names as src/Os.cs has for Windows.</summary>
public static partial class Os
{
    public const string SqliteDll = "e_sqlite3";
    public const string Here = "this server";
    public static string PathExample => InContainer ? "/backups" : "/mnt/backups/plex";
    public const StringComparison Names = StringComparison.Ordinal;

    /// <summary>The machine's own language, as Linux writes it ("fr_CA.UTF-8"), or "" when it doesn't say. A service or a
    /// container isn't told it, so it's looked up where it's set; for a container, whoever sets it up passes it in.</summary>
    public static string Language => Env.Language ?? Locale(new[] { Environment.GetEnvironmentVariable("STORMKEEPER_LANGUAGE") }
        .Concat(InContainer ? Array.Empty<string>() : FromFiles("/etc/locale.conf", "/etc/default/locale"))
        .Concat(new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(Environment.GetEnvironmentVariable)));
    public const string LanguageOf = "This server";
    public static string LanguageName(string code) => code;

    /// <summary>The first that's a language: C and POSIX are for none in particular.</summary>
    public static string Locale(IEnumerable<string> said) => said.Select(s => (s ?? "").Trim()).FirstOrDefault(s => s != "" && s.Split('.', '@')[0] is not ("C" or "POSIX")) ?? "";

    /// <summary>What such files say: lines like LANG="de_DE.UTF-8". What messages are shown in counts before the rest.</summary>
    public static IEnumerable<string> FromFiles(params string[] files)
    {
        foreach (var f in files)
        {
            string[] lines;
            try { lines = File.ReadAllLines(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var name in new[] { "LC_ALL", "LC_MESSAGES", "LANG" })
                if (lines.Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(name + "=")) is string line) yield return line[(name.Length + 1)..].Trim().Trim('"', '\'');
        }
    }

    static string computer;
    /// <summary>Whose a backup is. A container's own name is new each time it's made again (every update), and then none of
    /// the old backups would count as this one's: so it's a name made once, kept with the settings.</summary>
    public static string Computer
    {
        get
        {
            if (computer != null) return computer;
            string f = Store.PathOf("computer.txt");
            if (File.Exists(f) && File.ReadAllText(f).Trim() is { Length: > 0 } had) return computer = had;
            Directory.CreateDirectory(Env.Data);
            string made = "linux-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
            File.WriteAllText(f, made);
            return computer = made;
        }
    }

    public static (long free, long total)? Space(string folder)
    {
        try { var d = new DriveInfo(folder); return (d.AvailableFreeSpace, d.TotalSize); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    public static string DriveOf(string folder) => Mounts.Of(folder)?.Top ?? folder;
    public static bool DiskFull(Exception e) => (e.HResult & 0xFFFF) is 28 or 122;          // ENOSPC, EDQUOT

    public static void StayAwake(bool yes) { }

    public static string WhyNotFolder(string folder)
    {
        // (the container's own disk goes when the container does, which is at every update)
        if (InContainer && Mounts.Of(folder)?.Top == "/")
            return $"{folder} is inside StormKeeper's own container, so backups there would be lost at its next update. Use a folder that's shared with the container, such as /backups.";
        if ((Path.GetFullPath(folder) + "/").StartsWith(Path.GetFullPath(Env.Data).TrimEnd('/') + "/", Names)) return $"{folder} is where StormKeeper keeps its own settings. Use another folder, such as {PathExample}.";
        return Marker.WhyNot(folder);
    }

    /// <summary>Set by the Docker image. Otherwise it's a service on the machine itself (native/install.sh).</summary>
    public static bool InContainer => Environment.GetEnvironmentVariable("STORMKEEPER_CONTAINER") == "1";

    [DllImport("libc", SetLastError = true)] static extern int statx(int dir, byte[] path, int flags, uint mask, byte[] to);

    /// <summary>A file, or a link to one. A pipe or socket among them would be waited on for ever.</summary>
    public static bool Ordinary(string file)
    {
        var b = new byte[256];
        // (one that's gone, or a link to nothing, is left for the copying to count)
        return statx(-100, System.Text.Encoding.UTF8.GetBytes(file + "\0"), 0, 1, b) != 0 || (BitConverter.ToUInt16(b, 28) & 0xF000) == 0x8000;
    }

    /// <summary>Who may read a copy: whoever may read the file (Plex's settings, with its sign-in, are only for their owner).</summary>
    public static void SameAccess(string from, string to)
    {
        // (some shares have no such permissions to set)
        try { File.SetUnixFileMode(to, File.GetUnixFileMode(from)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>As Sqlite.Snapshot, and also where that can't work: SQLite needs its -shm file beside a database, which goes
    /// when Plex is stopped, and can't make one in a folder it may only read. Nobody's writing then, so the file itself is
    /// copied, and copied again if anything about it changed meanwhile.</summary>
    public static void CopyDatabase(string from, string to, Action<long> copied, CancellationToken ct)
    {
        lock (DbCheck.Copying) CopyNow(from, to, copied, ct);
    }

    static void CopyNow(string from, string to, Action<long> copied, CancellationToken ct)
    {
        for (int go = 1; ; go++)
        {
            if (!Wal(from) || File.Exists(from + "-shm")) { Sqlite.Snapshot(from, to, copied, ct); return; }
            var before = Look(from);
            long told = 0;
            try
            {
                told += CopyFile(from, to, copied, ct);
                bool wal = File.Exists(from + "-wal");
                if (wal) CopyFile(from + "-wal", to + "-wal", _ => { }, ct);
                if (Look(from) == before)
                {
                    if (wal) DbCheck.Settle(to);
                    return;
                }
            }
            catch (FileNotFoundException) when (go < 5) { }
            copied(-told);
            foreach (var x in new[] { "", "-wal", "-shm" }) File.Delete(to + x);
            if (go == 5) throw new BackupException($"{Path.GetFileName(from)} kept changing while it was being copied. Is Plex just starting or stopping?");
            if (ct.WaitHandle.WaitOne(1000)) ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Whether a database keeps what's new in a -wal file (its header says).</summary>
    static bool Wal(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[20];
        return s.ReadAtLeast(b, 20, false) == 20 && b[18] == 2;
    }

    static string Look(string db) => string.Join("|", new[] { "", "-wal", "-shm" }.Select(x => new FileInfo(db + x)).Select(f => f.Exists ? $"{f.Length},{f.LastWriteTimeUtc.Ticks}" : "none"));

    static long CopyFile(string from, string to, Action<long> copied, CancellationToken ct)
    {
        using var r = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        using var w = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1);
        var buf = new byte[1 << 20];
        long all = 0;
        for (int n; (n = r.Read(buf)) > 0; all += n) { ct.ThrowIfCancellationRequested(); w.Write(buf, 0, n); copied(n); }
        return all;
    }
}

/// <summary>The folders shared with this container, or the disks of this machine.</summary>
public static class Mounts
{
    public record Mount(string Top, string Type, bool Writable);

    static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\\([0-7]{3})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());

    public static List<Mount> All(string from = "/proc/self/mountinfo")
    {
        var all = new List<Mount>();
        foreach (var line in File.ReadAllLines(from))
        {
            var f = line.Split(' ');
            int dash = Array.IndexOf(f, "-");
            if (dash < 6 || dash + 3 >= f.Length) continue;
            bool ro = f[5].Split(',').Contains("ro") || f[dash + 3].Split(',').Contains("ro");
            all.Add(new Mount(Plain(f[4]), f[dash + 1], !ro));
        }
        return all;
    }

    /// <summary>The one a path is in (the last line for a place is what's on top there).</summary>
    public static Mount Of(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            return All().Where(m => m.Top == "/" || path == m.Top || path.StartsWith(m.Top + "/", StringComparison.Ordinal)).OrderBy(m => m.Top.Length).LastOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Where backups could go: the folders a person shared with the container, or the one chosen in the installer
    /// (the rest of the machine is for Browse).</summary>
    public static List<string> ForBackups() => Os.InContainer ? Writable().OrderBy(m => m != "/backups").ToList() : new[] { Environment.GetEnvironmentVariable("STORMKEEPER_BACKUPS") }.Where(f => !string.IsNullOrEmpty(f)).ToList();

    /// <summary>A folder of Windows' or a Mac's, which Docker Desktop hands on to its containers: SQLite's locks can't be counted on there.</summary>
    public static bool HandedOn(string path) => Os.InContainer && Of(path)?.Type is "9p" or "drvfs" or "virtiofs" or "fakeowner" or "fuse.grpcfuse" or "grpcfuse" or "fuse.osxfs" or "osxfs";

    static readonly string[] System_ = { "/proc", "/sys", "/dev", "/etc", "/run", "/tmp", "/var/run" };
    /// <summary>The folders shared with this container to be written to, but for StormKeeper's own and any with Plex's data in.</summary>
    public static List<string> Writable() => All().Where(m => m.Writable && m.Top != "/" && !System_.Any(s => m.Top == s || m.Top.StartsWith(s + "/")) && !Files.Same(m.Top, Env.Data)
        && !Plex.DataFolder.StartsWith(m.Top + "/", StringComparison.Ordinal) && Directory.Exists(m.Top)).Select(m => m.Top).Distinct().Order().ToList();
}

/// <summary>A small file in each folder chosen for backups. On Linux a drive that isn't attached leaves an ordinary empty
/// folder in its place, and backups would go on the system's own disk without a word: the file's missing then.</summary>
public static class Marker
{
    const string File_ = ".stormkeeper-folder", Known = "backup-folders.json";
    public class Folders { public List<string> Chosen { get; set; } = new(); }

    public static string WhyNot(string folder) =>
        Store.Load<Folders>(Known).Chosen.Any(f => Files.Same(f, folder)) && !File.Exists(Path.Combine(folder, File_))
            ? $"{folder} isn't the folder it was when it was chosen. Is its drive or share attached? If you've emptied it on purpose, save it again in Settings." : null;

    /// <summary>When it's chosen.</summary>
    public static void Put(params string[] folders)
    {
        foreach (var f in folders) File.WriteAllText(Path.Combine(f, File_), "StormKeeper looks for this file to know that this is really its backup folder.\n");
        Store.Save(Known, new Folders { Chosen = folders.ToList() });
    }

    public static void Forget() => File.Delete(Store.PathOf(Known));
}

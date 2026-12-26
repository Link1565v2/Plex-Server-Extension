using System.Runtime.InteropServices;
using System.Text;

namespace PlexBackupApp;

/// <summary>Looking at a database without Plex's own SQLite, which is inside Plex's container. Plex sorts by rules of its
/// own that ordinary SQLite doesn't have: any it asks for are stood in for, which is enough for quick_check (it reads every
/// page and row, but doesn't compare the order of the indexes).</summary>
public static class DbCheck
{
    const string Dll = Os.SqliteDll;
    delegate int Row(IntPtr a, int n, IntPtr values, IntPtr names);
    delegate int Compare(IntPtr a, int n1, IntPtr p1, int n2, IntPtr p2);
    delegate void Needed(IntPtr a, IntPtr db, int encoding, IntPtr name);
    [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Dll)] static extern int sqlite3_exec(IntPtr db, byte[] sql, Row row, IntPtr arg, IntPtr err);
    [DllImport(Dll)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Dll)] static extern int sqlite3_collation_needed(IntPtr db, IntPtr arg, Needed needed);
    [DllImport(Dll)] static extern int sqlite3_create_collation(IntPtr db, IntPtr name, int encoding, IntPtr arg, Compare compare);
    [DllImport(Dll)] static extern void sqlite3_progress_handler(IntPtr db, int every, Stop stop, IntPtr arg);
    delegate int Stop(IntPtr a);

    static byte[] U(string s) => Encoding.UTF8.GetBytes(s + "\0");
    static readonly Compare Bytes = (_, n, p, m, q) =>
    {
        for (int i = 0; i < n && i < m; i++) { int d = Marshal.ReadByte(p, i) - Marshal.ReadByte(q, i); if (d != 0) return d; }
        return n - m;
    };
    static readonly Needed StandIn = (_, db, encoding, name) => sqlite3_create_collation(db, name, encoding, IntPtr.Zero, Bytes);

    /// <summary>What it says to one statement, a line for each row.</summary>
    public static List<string> Ask(string file, string sql, CancellationToken ct = default) => With(file, ct, ask => ask(sql));

    /// <summary>Several statements with the database opened just once: opening and closing it makes and takes away files beside
    /// it, which in a folder of Windows' (Docker Desktop) takes a while.</summary>
    static T With<T>(string file, CancellationToken ct, Func<Func<string, List<string>>, T> work)
    {
        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(U(file), out db, 2, IntPtr.Zero) != 0) throw new BackupException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
            sqlite3_collation_needed(db, IntPtr.Zero, StandIn);
            Stop stop = _ => ct.IsCancellationRequested ? 1 : 0;
            sqlite3_progress_handler(db, 100_000, stop, IntPtr.Zero);
            var said = work(sql =>
            {
                var rows = new List<string>();
                Row row = (_, n, v, _) => { rows.Add(string.Join("|", Enumerable.Range(0, n).Select(i => Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(v, i * IntPtr.Size))))); return 0; };
                int rc = sqlite3_exec(db, U(sql), row, IntPtr.Zero, IntPtr.Zero);
                GC.KeepAlive(row);
                ct.ThrowIfCancellationRequested();
                return rc == 0 ? rows : throw new BackupException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
            });
            GC.KeepAlive(stop);
            return said;
        }
        finally { if (db != IntPtr.Zero) sqlite3_close(db); }
    }

    /// <summary>A copy that came with its -wal file: made one file again.</summary>
    public static void Settle(string file)
    {
        Ask(file, "PRAGMA wal_checkpoint(TRUNCATE);");
        foreach (var x in new[] { "-wal", "-shm" }) File.Delete(file + x);
    }

    /// <summary>Null: sound. "?" first: it couldn't be checked. Otherwise what's wrong.</summary>
    public static string Fault(string file, CancellationToken ct)
    {
        var said = new List<string>();
        // (one table after another, with its indexes. Asked for all at once, it also tries Plex's search tables, which cut
        // words up in a way ordinary SQLite can't, and ends there. What those keep is in ordinary tables, looked at too)
        try
        {
            With(file, ct, ask =>
            {
                foreach (var t in ask("SELECT name FROM sqlite_master WHERE type='table' AND rootpage>0;"))
                    said.AddRange(ask($"PRAGMA quick_check(\"{t.Replace("\"", "\"\"")}\");"));
                return true;
            });
        }
        // (damaged badly enough that it can't be read at all is a fault too)
        catch (BackupException e) { return e.Message.Contains("malformed") || e.Message.Contains("not a database") ? e.Message : "?" + e.Message; }
        finally { foreach (var x in new[] { "-wal", "-shm" }) try { File.Delete(file + x); } catch (IOException) { } }
        var bad = said.SelectMany(s => s.Split('\n')).Where(s => s != "ok").ToList();
        return bad.Count == 0 ? null : string.Join("; ", bad.Take(3));
    }

    [StructLayout(LayoutKind.Sequential)] struct Flock { public short Type, Whence; public long Start, Length; public int Pid; }
    [DllImport("libc", SetLastError = true)] static extern int fcntl(int fd, int what, ref Flock l);

    /// <summary>Whether another program, in any container, has this database open: SQLite keeps a lock on byte 128 of its
    /// -shm file all that time. Not asked while this app is copying one (closing the file here would drop the copy's own
    /// locks): it had been asked before that began, so the answer's yes.</summary>
    public static bool InUse(string db)
    {
        if (!Monitor.TryEnter(Copying)) return true;
        try { return Locked(db); }
        finally { Monitor.Exit(Copying); }
    }

    /// <summary>Held while a database is being copied.</summary>
    public static readonly object Copying = new();

    static bool Locked(string db)
    {
        if (!File.Exists(db + "-shm")) return false;
        using var s = new FileStream(db + "-shm", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var l = new Flock { Type = 1, Start = 128, Length = 1 };
        if (fcntl((int)s.SafeFileHandle.DangerousGetHandle(), 5, ref l) != 0) throw new IOException("Its lock couldn't be looked at.");
        return l.Type != 2;
    }
}

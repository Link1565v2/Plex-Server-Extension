using System.Runtime.InteropServices;
using System.Text;

namespace PlexBackupApp;

/// <summary>Copies a database that's in use, with SQLite's own backup functions (on Windows, the copy of SQLite that
/// comes with it). It copies whole pages, so it doesn't need Plex's additions to SQLite, and what's still in the -wal file is
/// included. A plain file copy of a database in use can be torn; this can't.</summary>
public static class Sqlite
{
    const string Dll = Os.SqliteDll;
    [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr arg, IntPtr err);
    [DllImport(Dll)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Dll)] static extern IntPtr sqlite3_backup_init(IntPtr dest, byte[] destName, IntPtr src, byte[] srcName);
    [DllImport(Dll)] static extern int sqlite3_backup_step(IntPtr b, int pages);
    [DllImport(Dll)] static extern int sqlite3_backup_finish(IntPtr b);
    [DllImport(Dll)] static extern int sqlite3_backup_remaining(IntPtr b);
    [DllImport(Dll)] static extern int sqlite3_backup_pagecount(IntPtr b);
    const int ReadOnly = 1, ReadWrite = 2, Create = 4, Ok = 0, Busy = 5, Locked = 6, Done = 101;

    static byte[] U(string s) => Encoding.UTF8.GetBytes(s + "\0");
    static string Err(IntPtr db) => Marshal.PtrToStringUTF8(sqlite3_errmsg(db));

    public static bool IsDatabase(string file)
    {
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[16];
            return s.ReadAtLeast(b, 16, false) == 16 && Encoding.ASCII.GetString(b) == "SQLite format 3\0";
        }
        catch (IOException) { return false; }
    }

    public static void Snapshot(string source, string dest, Action<long> copied, CancellationToken ct)
    {
        IntPtr src = IntPtr.Zero, dst = IntPtr.Zero;
        string name = Path.GetFileName(source);
        long size = new FileInfo(source).Length, told = 0;
        try
        {
            if (sqlite3_open_v2(U(source), out src, ReadOnly, IntPtr.Zero) != Ok) throw new BackupException($"{name} couldn't be opened: {Err(src)}");
            sqlite3_busy_timeout(src, 30000);
            // One read transaction held for the whole copy: everything comes from the same moment, and Plex can go on
            // writing meanwhile (its databases are in WAL mode).
            if (sqlite3_exec(src, U("BEGIN; SELECT count(*) FROM sqlite_master;"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != Ok)
                throw new BackupException($"{name} couldn't be read: {Err(src)}");
            if (sqlite3_open_v2(U(dest), out dst, ReadWrite | Create, IntPtr.Zero) != Ok) throw new BackupException($"{name}'s copy couldn't be made: {Err(dst)}");
            IntPtr b = sqlite3_backup_init(dst, U("main"), src, U("main"));
            if (b == IntPtr.Zero) throw new BackupException($"{name} couldn't be copied: {Err(dst)}");
            int rc = Ok, waits = 0;
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    rc = sqlite3_backup_step(b, 4000);
                    if (rc == Ok || rc == Done)
                    {
                        waits = 0;
                        int all = sqlite3_backup_pagecount(b);
                        long now = all == 0 ? size : (long)(size * (1 - sqlite3_backup_remaining(b) / (double)all));
                        copied(now - told);
                        told = now;
                        if (rc == Done) break;
                    }
                    else if ((rc == Busy || rc == Locked) && ++waits < 120) Thread.Sleep(500);
                    else break;
                }
            }
            finally
            {
                int end = sqlite3_backup_finish(b);
                if (rc == Done) rc = end == Ok ? Done : end;
            }
            if (rc != Done) throw new BackupException($"{name} couldn't be copied: {Err(dst)} ({rc})");
            sqlite3_exec(src, U("COMMIT"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            if (src != IntPtr.Zero) sqlite3_close(src);
            if (dst != IntPtr.Zero) sqlite3_close(dst);
        }
    }
}

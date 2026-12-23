namespace PlexBackupApp;

/// <summary>Puts a backup back. It's copied beside Plex's folder and checked first, with Plex still running; only then is
/// Plex stopped and the two swapped. The folder that was there is kept, never deleted, and goes back if the swap fails.</summary>
public static class RestoreJob
{
    /// <summary>Where the backup holds what's to be restored, or null if it doesn't.</summary>
    public static string Source(BackupItem b, bool everything)
    {
        string root = Path.Combine(b.Path, "Plex Media Server");
        string dir = everything ? root : Path.Combine(Directory.Exists(root) ? root : b.Path, Plex.DatabasesPart);
        string lib = everything ? Path.Combine(dir, Plex.DatabasesPart, Plex.LibraryDb) : Path.Combine(dir, Plex.LibraryDb);
        return File.Exists(lib) ? dir : null;
    }

    public record Result(string KeptOld, string Warning);

    public static Result Run(BackupItem b, bool everything, bool registry, Progress p, CancellationToken ct, bool anyway = false)
    {
        string from = Source(b, everything) ?? throw new BackupException("That backup has no Plex library database in it, so it can't be restored.");
        string target = everything ? Plex.DataFolder : Plex.Databases;
        string staging = target + ".restoring", old = target + $".before-restore-{DateTime.Now:yyMMdd-HHmmss}";
        string regFile = Path.Combine(b.Path, Backups.RegFile), warning = null;
        registry &= everything;
        if (registry && !File.Exists(regFile)) throw new BackupException("That backup has no registry settings. Untick them to restore without.");

        p.Start("Looking at the backup…");
        var list = new DirectoryInfo(from).EnumerateFiles("*", Files.Everything).Select(f => new Files.Entry(Path.GetRelativePath(from, f.FullName), f.Length)).ToList();
        long total = list.Sum(e => e.Length);
        string parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        Files.NeedSpace(parent, total, "the restore (what's there now is kept until you delete it)");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        try
        {
            p.Start("Copying the backup…", total);
            foreach (var d in new DirectoryInfo(from).EnumerateDirectories("*", Files.Everything)) Directory.CreateDirectory(Path.Combine(staging, Path.GetRelativePath(from, d.FullName)));
            var (files, _, _, failed) = Files.Copy(from, staging, list, p, ct);
            if (failed.Count > 0 || files != list.Count) throw new BackupException("The backup couldn't all be read, so nothing was changed. " + failed.FirstOrDefault());

            p.Start("Checking the databases…");
            string dbDir = everything ? Path.Combine(staging, Plex.DatabasesPart) : staging;
            foreach (var db in Directory.GetFiles(dbDir, "*.db").Where(Sqlite.IsDatabase))
            {
                ct.ThrowIfCancellationRequested();
                string bad = Plex.CheckDatabase(db, ct);
                if (bad == null) continue;
                if (!Plex.IsLibrary(db)) { Log.Write($"Note: {Path.GetFileName(db)} in the backup has a fault; Plex can make it afresh: {bad}"); continue; }
                if (bad[0] != '?' && !anyway) throw new BackupException($"The backup's {Path.GetFileName(db)} is damaged, so nothing was changed: {bad}");
                warning = bad[0] == '?' ? "The databases couldn't be checked first: " + bad[1..] : $"Restored as you asked, though {Path.GetFileName(db)} has a fault: {bad}";
            }
            ct.ThrowIfCancellationRequested();

            // From here on it isn't cancelled: it's quick, and half done is the worst of both.
            bool wasRunning = Plex.IsRunning, lost = false;
            p.Start("Stopping Plex and swapping the folders…");
            try
            {
                KeepPlexPause.Begin();
                Plex.Stop();
                if (Directory.Exists(target)) Move(target, old); else old = null;
                try { Move(staging, target); }
                catch (Exception e)
                {
                    if (old == null) throw;
                    try { Move(old, target); }
                    catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                    {
                        // (Plex started now would find no data folder, and make an empty library)
                        lost = true;
                        throw new BackupException($"The restore stopped part way ({e.Message}), and what was there couldn't be put back ({back.Message}). Nothing is lost: Plex's data is in {old}. Plex has been left stopped. Rename that folder back to {Path.GetFileName(target)} before starting Plex.");
                    }
                    throw;
                }
                if (registry)
                {
                    try
                    {
                        Directory.CreateDirectory(Env.Data);
                        Plex.ExportRegistry(Store.PathOf($"registry-before-restore-{DateTime.Now:yyMMdd-HHmmss}.reg"));
                        Plex.ImportRegistry(regFile);
                    }
                    catch (Exception e) { warning = "The files are restored, but not the registry settings: " + e.Message; }
                }
            }
            finally
            {
                if (wasRunning && !lost) try { Plex.Start(); } catch (Exception e) { warning = "Plex couldn't be started again: " + e.Message; }
                KeepPlexPause.End();
            }
            return new Result(old, warning);
        }
        finally
        {
            if (Directory.Exists(staging))
                try { Directory.Delete(staging, true); } catch (Exception e) { Log.Write($"The restore's working copy couldn't be cleared: {staging}: {e.Message}"); }
        }
    }

    /// <summary>Something may still have a file open for a moment after Plex goes (StormAmp reading the library, say).</summary>
    static void Move(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (i == 60) throw new BackupException($"{from} is in use by another program, so it couldn't be swapped: {e.Message}");
                Thread.Sleep(500);
            }
        }
    }
}

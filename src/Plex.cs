using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>This PC's Plex Media Server: its folders, its settings in the registry, stopping and starting it.</summary>
public static class Plex
{
    public static string DataFolder
    {
        get
        {
            if (Env.PlexData != null) return Env.PlexData;
            string root = Registry.CurrentUser.OpenSubKey(Env.PlexKey)?.GetValue("LocalAppDataPath") as string;
            if (string.IsNullOrWhiteSpace(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(root, "Plex Media Server");
        }
    }

    public static readonly string DatabasesPart = Path.Combine("Plug-in Support", "Databases");
    public const string LibraryDb = "com.plexapp.plugins.library.db";
    /// <summary>The library itself (and its pictures): what matters in a backup. Plex makes the others (the TV guide, DLNA) afresh.</summary>
    public static bool IsLibrary(string file) => Path.GetFileName(file).StartsWith("com.plexapp.plugins.library.", StringComparison.OrdinalIgnoreCase);
    public static string Databases => Path.Combine(DataFolder, DatabasesPart);
    public static bool Found => File.Exists(Path.Combine(Databases, LibraryDb));
    /// <summary>Why it can't be backed up as things are, or null.</summary>
    public static string WhyNot => Found ? null : $"Plex's library database isn't in {Databases}. (If Plex is in Docker, it needs StormKeeper's Docker version, not this one.)";

    public static string Exe
    {
        get
        {
            if (Env.PlexExe != null) return Env.PlexExe;
            if (found != null && File.Exists(found)) return found;
            foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string p = Path.Combine(Environment.GetFolderPath(f), @"Plex\Plex Media Server", ExeName);
                if (File.Exists(p)) return found = p;
            }
            // Installed somewhere else: where its setup says, else where one that's running now is.
            return found = Installed() ?? RunningElsewhere();
        }
    }

    const string ExeName = "Plex Media Server.exe";
    static string found;

    /// <summary>The folder Plex's own setup wrote down (it lets the person choose one).</summary>
    static string Installed()
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var k = root.OpenSubKey(@"SOFTWARE\Plex, Inc.\Plex Media Server");
                if (k?.GetValue("InstallFolder") is string dir && dir.Trim() != "" && Path.Combine(dir.Trim(), ExeName) is string p && File.Exists(p)) return p;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return null;
    }

    /// <summary>A running "Plex Media Server.exe" with Plex's own SQLite beside it (so not just anything of that name).</summary>
    static string RunningElsewhere()
    {
        string at = null;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
            using (p)
                if (at == null && PathOf(p.Id) is string path && File.Exists(Path.Combine(Path.GetDirectoryName(path), "Plex SQLite.exe"))) at = path;
        return at;
    }

    /// <summary>Something called Plex Media Server is running whose place Windows won't tell this app (it runs as a
    /// service, or as someone else), so it can't be stopped from here. Looked at for a few seconds: one that's just been
    /// ended can look like that for a moment.</summary>
    static bool RunsOutOfReach()
    {
        for (int i = 0; ; i++)
        {
            bool any = false;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName))) using (p) any |= PathOf(p.Id) == null;
            if (!any) return false;
            if (i == 10) return true;
            Thread.Sleep(500);
        }
    }

    const string OutOfReach = "Plex Media Server is running, but not where this app can stop it (as a service, or as another Windows user?).";

    public static string Token => Registry.CurrentUser.OpenSubKey(Env.PlexKey)?.GetValue("PlexOnlineToken") as string;

    // ------------------------------------------------------------ running, stopping, starting
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static string PathOf(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);         // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Programs running from Plex Media Server's own folder. Not the Plex Update Service (it doesn't use the
    /// databases, and belongs to Windows), and not Plexamp or the Plex player, which live elsewhere.</summary>
    static List<Process> Running()
    {
        var found = new List<Process>();
        string exe = Exe;
        if (exe == null) return found;
        string dir = Path.GetDirectoryName(exe) + "\\";
        foreach (var p in Process.GetProcesses())
        {
            string path = PathOf(p.Id);
            if (path != null && path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(path).StartsWith("Plex Update Service", StringComparison.OrdinalIgnoreCase)) found.Add(p);
            else p.Dispose();
        }
        return found;
    }

    public static bool IsRunning
    {
        get
        {
            string exe = Exe;
            return exe != null && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Any(p => string.Equals(PathOf(p.Id), exe, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>As IsRunning, but one whose place Windows won't tell counts too: it's never started on top of.</summary>
    public static bool MayBeRunning => Exe is string exe && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Any(p => PathOf(p.Id) is not string at || string.Equals(at, exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>Stops Plex: asked to close first, then ended if it hasn't gone in 20 seconds.</summary>
    public static void Stop()
    {
        string exe = Exe;
        // (never said to be stopped when it can't be told that it is)
        // (and looked at first, so the copy that can be stopped isn't, for nothing)
        if (RunsOutOfReach()) throw new BackupException(OutOfReach);
        if (exe == null) return;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            if (string.Equals(PathOf(p.Id), exe, StringComparison.OrdinalIgnoreCase)) Tool("taskkill.exe", "/PID", p.Id.ToString());
        var until = DateTime.Now.AddSeconds(20);
        while (IsRunning && DateTime.Now < until) Thread.Sleep(500);
        for (int i = 0; i < 10; i++)
        {
            var left = Running();
            if (left.Count == 0) break;
            foreach (var p in left) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            Thread.Sleep(500);
        }
        if (Running().Count > 0) throw new BackupException("Plex Media Server couldn't be stopped.");
        if (RunsOutOfReach()) throw new BackupException(OutOfReach);
    }

    /// <summary>Not beside one that's running anywhere, out of reach included: two at once share one library.</summary>
    public static void Start()
    {
        string exe = Exe;
        if (exe == null || !File.Exists(exe) || IsRunning) return;
        if (RunsOutOfReach()) { Log.Write("Plex Media Server wasn't started: it's already running, as a service or as another Windows user"); return; }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
        Log.Write("Started Plex Media Server");
    }

    // ------------------------------------------------------------ small command-line tools
    public static (int code, string output) Tool(string exe, params string[] args) => Tool(exe, CancellationToken.None, 2, args);

    /// <summary>Ended, with everything it started, if it's cancelled or takes longer than this.</summary>
    static (int code, string output) Tool(string exe, CancellationToken ct, int minutes, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEndAsync();
        var o = p.StandardOutput.ReadToEndAsync();
        for (var until = DateTime.Now.AddMinutes(minutes); !p.WaitForExit(250);)
        {
            if (!ct.IsCancellationRequested && DateTime.Now < until) continue;
            try { p.Kill(true); } catch { }
            ct.ThrowIfCancellationRequested();
            throw new BackupException($"{Path.GetFileName(exe)} didn't finish within {minutes} minutes.");
        }
        return (p.ExitCode, (o.Result + err.Result).Trim());
    }

    /// <summary>What a backup keeps of Plex besides its databases or data folder: its settings in the registry.</summary>
    public static void SaveSettings(string backup) => ExportRegistry(Path.Combine(backup, Backups.RegFile));

    public static void ExportRegistry(string file)
    {
        var (code, output) = Tool("reg.exe", "export", @"HKCU\" + Env.PlexKey, file, "/y");
        if (code != 0 || !File.Exists(file)) throw new BackupException("Plex's registry settings couldn't be saved: " + output);
    }

    public static void ImportRegistry(string file)
    {
        var (code, output) = Tool("reg.exe", "import", file);
        if (code != 0) throw new BackupException("Plex's registry settings couldn't be put back: " + output);
    }

    /// <summary>Checks a database nothing else is using, with Plex's own SQLite (the ordinary one lacks Plex's
    /// additions and can't). Null: sound. "?" first: it couldn't be checked. (Plex SQLite.exe is only a launcher: it runs
    /// the "Plex Media Server.exe" beside it as a command-line tool, so for that while Plex looks to be running.)</summary>
    public static string CheckDatabase(string file, CancellationToken ct)
    {
        string tool = Env.PlexSqlite ?? (Exe == null ? null : Path.Combine(Path.GetDirectoryName(Exe), "Plex SQLite.exe"));
        if (tool == null || !File.Exists(tool)) return "?Plex SQLite.exe isn't there to check it with";
        int code; string output;
        try { (code, output) = Tool(tool, ct, 60, file, "PRAGMA integrity_check(5);"); }
        catch (BackupException e) { return "?" + e.Message; }
        if (code == 0 && output == "ok") return null;
        return output.Length == 0 ? $"?Plex SQLite ended with code {code}" : string.Join("; ", output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3));
    }
}

/// <summary>A note on disk while a backup has Plex stopped, so if this app (or the PC) goes down in between, Plex is
/// started again at the next start rather than left off.</summary>
public static class PlexStopped
{
    static string Note => Store.PathOf("plex-stopped.txt");

    public static void Begin()
    {
        try { Directory.CreateDirectory(Env.Data); File.WriteAllText(Note, "Plex is stopped for a backup, and is started again when StormKeeper is done."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void End()
    {
        try { File.Delete(Note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>At the start.</summary>
    public static void Resume()
    {
        if (!File.Exists(Note)) return;
        End();
        try
        {
            if (Plex.MayBeRunning) return;
            Plex.Start();
            Log.Write("Plex had been stopped for a backup that was cut short, so it's been started again");
        }
        catch (Exception e) { Log.Write("Plex had been stopped for a backup that was cut short, and couldn't be started again: " + e.Message); }
    }
}

/// <summary>Around anything that needs Plex to stay stopped: holds this app's own Keep Plex Running, and StormAmp's.
/// StormAmp's starts Plex again within a minute of it stopping, which would be part way
/// through a copy. It's switched off while Plex has to be stopped, and back on after. A note on disk means it's put
/// back at the next start even if this app (or the PC) went down in between.</summary>
public static class KeepPlexPause
{
    const string Value = "KeepPlexRunning";
    static string Note => Store.PathOf("keep-plex-paused.txt");

    public static void Begin()
    {
        KeepAlive.Held = true;
        using var k = Registry.CurrentUser.OpenSubKey(Env.StormAmpKey, true);
        if (k?.GetValue(Value) is not int on || on != 1) return;
        Directory.CreateDirectory(Env.Data);
        File.WriteAllText(Note, "StormAmp's Keep Plex Running is paused, and goes back on when StormKeeper is done.");
        k.SetValue(Value, 0, RegistryValueKind.DWord);
        Log.Write("Paused StormAmp's Keep Plex Running");
    }

    public static void End()
    {
        KeepAlive.Held = false;
        if (!File.Exists(Note)) return;
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Env.StormAmpKey, true)) k?.SetValue(Value, 1, RegistryValueKind.DWord);
            File.Delete(Note);
            Log.Write("StormAmp's Keep Plex Running is back on");
        }
        catch (Exception e) { Log.Write("StormAmp's Keep Plex Running couldn't be switched back on: " + e.Message); }
    }
}

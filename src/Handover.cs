using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>Swaps the installed app for another version. A program can't be replaced while it runs, so this is a copy of it,
/// in the updates folder, started with --apply-update as the app closes. It waits for the app to be gone, keeps a copy of its
/// program files, runs the setup silently (or, for Roll Back, puts the kept copy back), starts the app in the tray and waits for
/// it to say it's up. If it doesn't, the version there was before is put back. How it went is left in updates\result.json
/// for the app to say. It never shows a window.</summary>
public static class Handover
{
    public const string Flag = "--apply-update", Updated = "--updated", Exe = "StormKeeper.exe";
    // (only these are kept and put back: whoever installed it chose the folder, and other things may be in it. ffmpeg
    // is only kept where an update changed it: see Slim)
    static readonly string[] Program_ = { Exe, "unins000.exe", "unins000.dat", "unins000.msg" };
    const string Dir = "matching", Tools = "ffmpeg";

    static string P(string name) => Updates.PathOf(name);
    static string Runner_ => P("StormKeeperUpdater.exe");
    static string Previous => P("previous");

    public record Up(string Version, int Pid);

    /// <summary>In the app: starts the copy that does the work.</summary>
    public static void Begin(UpdateJob job)
    {
        Directory.CreateDirectory(Updates.Folder);
        File.Delete(P("result.json"));
        File.Copy(Path.Combine(job.App, Exe), Runner_, true);
        Store.SaveTo(P("job.json"), job);
        Process.Start(new ProcessStartInfo(Runner_, Flag) { UseShellExecute = false, WorkingDirectory = Updates.Folder })?.Dispose();
    }

    /// <summary>In the app: it's up (its window's own thread is answering).</summary>
    public static void SayUp(string version)
    {
        try { Store.SaveTo(P("up.json"), new Up(version, Environment.ProcessId)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Updates: " + e.Message); }
    }

    /// <summary>In the app: what's left of the last one.</summary>
    public static void Tidy()
    {
        foreach (var f in new[] { Runner_, P("job.json") }) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { if (Directory.Exists(P("undo"))) Directory.Delete(P("undo"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static string Kept()
    {
        try { return File.Exists(Path.Combine(Previous, Exe)) ? File.ReadAllText(Path.Combine(Previous, "version.txt")).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------ in the updater
    static void Say(string line)
    {
        try { File.AppendAllText(P("update.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>How long the app has to say it's up.</summary>
    public static TimeSpan Wait = TimeSpan.FromMinutes(2);

    /// <summary>The updater's whole run. 0: it went as asked.</summary>
    /// <param name="mutex">What the app holds while it runs.</param>
    /// <param name="stuck">Neither version would start: the app isn't there to say so.</param>
    public static int Run(string mutex, Action<string> stuck)
    {
        UpdateJob job;
        try { job = Store.Read<UpdateJob>(P("job.json")); File.Delete(P("job.json")); }      // (once only, whatever happens)
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Say("Nothing to do: " + e.Message); return 2; }
        Say($"{(job.RollBack ? "Going back" : "Updating")} from {job.From} to {job.Version} in {job.App}");
        UpdateResult r;
        bool up = false;
        try { (r, up) = Do(job, mutex); }
        catch (Exception e)
        {
            Say(e.ToString());
            r = Bad(job, "it stopped with: " + e.Message);
            up = Start(job, job.From, mutex);
        }
        Say(r.Message);
        try { Store.SaveTo(P("result.json"), r); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message); }
        if (!up) stuck(r.Message + " It didn't start again, so please run the setup from GitHub.");
        return r.Ok ? 0 : 1;
    }

    static UpdateResult Bad(UpdateJob job, string why) => new() { At = DateTime.Now, Tried = job.RollBack ? "" : job.Version,
        Message = $"{(job.RollBack ? "Going back" : "Updating")} to {job.Version} didn't work: {why}. You're still on {job.From}." };

    static (UpdateResult, bool up) Do(UpdateJob job, string mutex)
    {
        if (!Closed(job, mutex)) return (Bad(job, "the app didn't close"), true);
        File.Delete(P("up.json"));

        string undo = job.RollBack ? P("undo") : Previous, why = null;
        FileStream held = null;
        try
        {
            if (!job.RollBack)
            {
                // Held from being checked until it has run, so what's checked is what runs; and the project's signature is looked at
                // again here, rather than taking job.json's word for it.
                held = new FileStream(Updates.SetupPath(job.Version), FileMode.Open, FileAccess.Read, FileShare.Read);
                string key = Updates.Feed().key;
                Release list;
                try { list = Updates.ReadList(Convert.FromBase64String(job.List), job.Signature, key); }
                catch (UpdateException e) { throw new UpdateException("the release " + e.Message); }
                if (list.Version != job.Version || list.Size != held.Length || list.Sha256 != Updates.Hash(held)) why = "the setup isn't the one the project signed";
                else if (Updates.Read(job.Version) <= Updates.Read(job.From)) why = "it isn't newer";
            }
            else if (Kept() != job.Version) why = "the earlier version isn't there any more";
            if (why == null) Keep(job.App, undo, job.From);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException or FormatException) { why = e.Message.TrimEnd('.'); }
        if (why != null) { held?.Dispose(); return (Bad(job, why), Start(job, job.From, mutex)); }      // (nothing's been changed)

        try
        {
            if (job.RollBack) PutBack(Previous, job.App);
            else
            {
                int code;
                using (held) code = Setup(job);
                if (code != 0) why = Needs() is string n ? $"it needs {n}, which isn't on this PC. Run its setup from GitHub yourself, as that can install it" : $"its setup stopped ({code})";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { why = e.Message.TrimEnd('.'); }
        if (why == null && Start(job, job.Version, mutex))
        {
            if (job.RollBack) { Forget(undo); Forget(Previous); }
            else Slim(Previous, job.App);
            Registered(job.App, job.Version);
            return (new() { Ok = true, At = DateTime.Now, Message = job.RollBack ? $"You're back on {job.Version}." : $"Updated to {job.Version}." }, true);
        }

        why ??= $"{job.Version} didn't start properly";
        Say(why + ": putting " + job.From + " back");
        End(job.App);
        PutBack(undo, job.App);
        Registered(job.App, job.From);
        bool up = Start(job, job.From, mutex);
        Forget(undo);                       // (it's what's installed again: nothing to go back to)
        return (Bad(job, why), up);
    }

    static bool Running(string mutex) { if (!Mutex.TryOpenExisting(mutex, out var m)) return false; m.Dispose(); return true; }

    static bool Closed(UpdateJob job, string mutex)
    {
        try { using var p = Process.GetProcessById(job.Pid); if (string.Equals(Of(p), Path.Combine(job.App, Exe), StringComparison.OrdinalIgnoreCase)) p.WaitForExit(60_000); }
        catch (ArgumentException) { }       // (gone already)
        for (int i = 0; i < 20 && Running(mutex); i++) Thread.Sleep(500);
        Thread.Sleep(500);
        return !Running(mutex);
    }

    static int Setup(UpdateJob job)
    {
        using var p = Process.Start(new ProcessStartInfo(Updates.SetupPath(job.Version), $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /DIR=\"{job.App}\" /LOG=\"{P("setup.log")}\"") { UseShellExecute = false, WorkingDirectory = Updates.Folder });
        if (!p.WaitForExit(15 * 60_000)) { p.Kill(true); p.WaitForExit(5000); return -1; }
        Say("The setup finished: " + p.ExitCode);
        return p.ExitCode;
    }

    /// <summary>What the setup said this PC hasn't got (setup.iss: a silent one never installs .NET, or asks), or null.</summary>
    static string Needs()
    {
        try { return File.ReadLines(P("setup.log")).Select(l => l.IndexOf("Needs: ") is int i and >= 0 ? l[(i + 7)..].Trim() : null).FirstOrDefault(l => l != null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Starts what's installed, in the tray, and waits for it to say it's up as this version, and stay up.</summary>
    static bool Start(UpdateJob job, string version, string mutex)
    {
        try
        {
            // (running already: someone opened it meanwhile, so the setup closed it and has opened it again)
            Process mine = null;
            if (!Running(mutex))
            {
                File.Delete(P("up.json"));
                mine = Process.Start(new ProcessStartInfo(Path.Combine(job.App, Exe), "--hidden " + Updated) { UseShellExecute = false, WorkingDirectory = job.App });
            }
            using var started = mine;
            for (var until = DateTime.Now + Wait; DateTime.Now < until; Thread.Sleep(500))
            {
                Up u;
                try { u = Store.Read<Up>(P("up.json")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
                {
                    if (mine is { HasExited: true } && !Running(mutex)) { Say($"{version} closed as soon as it started"); return false; }
                    continue;
                }
                if (u.Version != version) { Say($"It's {u.Version} that started, not {version}"); return false; }
                Thread.Sleep(5000);
                if (Running(mutex)) { Say($"{version} is up"); return true; }
                Say($"{version} started, then closed");
                return false;
            }
            Say($"{version} didn't say it's up");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Say($"{version} couldn't be started: {e.Message}"); }
        return false;
    }

    static string Of(Process p) { try { return p.MainModule?.FileName; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; } }

    /// <summary>The app in this folder, if it's stuck or half started.</summary>
    static void End(string app)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
            using (p) if (string.Equals(Of(p), Path.Combine(app, Exe), StringComparison.OrdinalIgnoreCase)) try { p.Kill(true); p.WaitForExit(10_000); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        Thread.Sleep(700);
    }

    // ------------------------------------------------------------ the program's files
    static void Keep(string app, string to, string version)
    {
        if (Directory.Exists(to)) Directory.Delete(to, true);
        Copy(app, to);
        File.WriteAllText(Path.Combine(to, "version.txt"), version);        // (last: without it, it isn't a whole copy)
    }

    static void PutBack(string from, string app)
    {
        if (!File.Exists(Path.Combine(from, "version.txt"))) throw new IOException("There's no whole copy to put back");
        Again(() => { if (Directory.Exists(Path.Combine(app, Dir))) Directory.Delete(Path.Combine(app, Dir), true); });
        Copy(from, app);
    }

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Program_) if (File.Exists(Path.Combine(from, f))) Again(() => File.Copy(Path.Combine(from, f), Path.Combine(to, f), true));
        foreach (var f in new[] { Dir, Tools }.Select(d => Path.Combine(from, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)))
        {
            string t = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t));
            Again(() => File.Copy(f, t, true));
        }
    }

    /// <summary>ffmpeg is over 200 MB and most updates bring the same one: what's the same in the new version isn't kept twice.
    /// Going back puts back what was kept, and leaves the rest as it is.</summary>
    static void Slim(string kept, string app)
    {
        string dir = Path.Combine(kept, Tools);
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                if (Same(f, Path.Combine(app, Path.GetRelativePath(kept, f)))) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message); }      // (only room lost)
    }

    static bool Same(string a, string b)
    {
        if (!File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var x = File.OpenRead(a);
        using var y = File.OpenRead(b);
        return Updates.Hash(x) == Updates.Hash(y);
    }

    /// <summary>A few tries: antivirus can hold a new file for a moment.</summary>
    static void Again(Action a)
    {
        for (int go = 1; ; go++)
            try { a(); return; }
            catch (Exception e) when (go < 10 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(1000); }
    }

    static void Forget(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message); } }

    /// <summary>Windows' list of installed apps says which version it is: the setup wrote it, so it's put right when files are put back.</summary>
    static void Registered(string app, string version)
    {
        const string where = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(where);
            foreach (var n in all?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = Registry.CurrentUser.OpenSubKey(where + "\\" + n, true);
                if (k?.GetValue("InstallLocation") is not string at || !Files.Same(at, app) || k.GetValue("DisplayVersion") is not string was || was == version) continue;
                k.SetValue("DisplayVersion", version);
                if (k.GetValue("DisplayName") is string name) k.SetValue("DisplayName", name.Replace(was, version));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Say(e.Message); }
    }
}

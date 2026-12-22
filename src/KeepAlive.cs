using System.Diagnostics;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>Keep Plex Running, as StormAmp's service has it: Plex Media Server is started when it's been missing at two
/// checks in a row, not while Plex is being updated, and not over and over if it won't stay up. It stands back where
/// StormAmp is doing it, and can't start Plex while this app has it stopped (Stop Plex, or a restore). Unlike a
/// service, this app only runs while someone's signed in.</summary>
public class KeepAlive(Func<bool> on)
{
    public TimeSpan Every = TimeSpan.FromSeconds(30), Gap = TimeSpan.FromMinutes(5);
    public Func<bool> Updating = () => Any(p => p.ProcessName.StartsWith("Plex-Media-Server", StringComparison.OrdinalIgnoreCase));
    public Func<bool> StormAmpDoes = () => StormAmpKeepsIt;

    int missing;
    DateTime last = DateTime.MinValue;
    string said;

    static readonly object gate = new();
    static bool held;
    /// <summary>While Plex has to stay stopped. One that's being started this moment is waited for, so Stop sees it.</summary>
    public static bool Held { get { lock (gate) return held; } set { lock (gate) held = value; } }

    static bool Any(Func<Process, bool> fits)
    {
        bool yes = false;
        foreach (var p in Process.GetProcesses()) using (p) try { yes |= fits(p); } catch (InvalidOperationException) { }
        return yes;
    }

    /// <summary>StormAmp's service is running, with its own Keep Plex Running on.</summary>
    public static bool StormAmpKeepsIt
    {
        get
        {
            if (StormAmp.Folder == null) return false;
            using var k = Registry.CurrentUser.OpenSubKey(Env.StormAmpKey);
            return k?.GetValue("KeepPlexRunning") is 1 && Any(p => p.ProcessName.Equals("StormAmpService", StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Watch() => new Thread(() =>
    {
        while (true)
        {
            Thread.Sleep(Every);
            try { Check(DateTime.Now); } catch (Exception e) { Say("couldn't start Plex: " + e.Message); }
        }
    }) { IsBackground = true, Name = "keep-plex" }.Start();

    /// <summary>Whether it started Plex.</summary>
    public bool Check(DateTime now)
    {
        if (!on() || Held || Plex.MayBeRunning || Updating() || StormAmpDoes()) { missing = 0; said = null; return false; }
        if (++missing < 2 || now - last < Gap) return false;
        string exe = Plex.Exe;
        if (exe == null || !File.Exists(exe)) { Say("Plex Media Server isn't installed where it's expected"); return false; }
        lock (gate)
        {
            if (held || Plex.MayBeRunning) return false;
            last = now;
            missing = 0;
            Log.Write("Keep Plex Running: Plex wasn't running");
            Plex.Start();
        }
        return true;
    }

    void Say(string what) { if (what != said) Log.Write("Keep Plex Running: " + what); said = what; }
}

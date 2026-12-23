using System.Runtime.InteropServices;

namespace PlexBackupApp;

/// <summary>Runs jobs, one at a time, when they're due or when asked.</summary>
public class Runner
{
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    public Settings Settings = Store.Load<Settings>("settings.json");
    public State State = Store.Load<State>("state.json");
    public Progress Progress { get; } = new();
    public volatile string Busy;                       // what's running, or null
    public event Action<string, string, bool> Told;    // title, text, good
    public event Action Changed;
    public DateTime Began = DateTime.Now;
    public DateTime LastBusy { get; private set; } = DateTime.Now;      // when something last ended
    public DateTime JobBegan { get; private set; }     // when the one running began
    CancellationTokenSource stop;
    readonly object gate = new();
    static readonly TimeSpan[] Waits = { TimeSpan.FromHours(1), TimeSpan.FromHours(4) };

    public void SaveSettings(Settings s)
    {
        foreach (Kind k in Enum.GetValues<Kind>())
            if (!Settings.Ready || !Settings.For(k).Same(s.For(k)))
            {
                var j = State.For(k);
                j.Since = DateTime.Now; j.RetryAt = null; j.Tries = 0;
            }
        Settings = s;
        Store.Save("settings.json", s);
        Store.Save("state.json", State);
        Changed?.Invoke();
    }

    public static bool Handled(Kind k) => k == Kind.Playlists && StormAmp.Folder != null;

    /// <summary>When it's next due (in the past: missed while the PC was off, so it runs soon).</summary>
    public DateTime? Next(Kind k)
    {
        if (!Settings.Ready || Handled(k)) return null;
        var j = State.For(k);
        var since = j.Since == default ? Began : j.Since;
        // (written down while the PC's clock was far ahead: or nothing would be due until then. Counted from a time that
        // stays put, not from now: from now, the next one would always be still to come)
        if (since > DateTime.Now.AddDays(1)) since = Began > DateTime.Now.AddDays(1) ? DateTime.Today : Began;
        var next = Settings.For(k).Next(since);
        return next != null && j.RetryAt is DateTime r && r < next ? r : next;
    }

    public void Tick(DateTime now)
    {
        // (a missed one waits a few minutes after sign-in, when everything else is starting too)
        if (Busy != null || now - Began < TimeSpan.FromMinutes(3)) return;
        foreach (Kind k in new[] { Kind.Database, Kind.Full, Kind.Playlists })
            if (Next(k) is DateTime d && d <= now) { Start(k, true); return; }
        if (goOn || Settings.Stereo.On && Settings.Stereo.Within(now) && now >= stereoAfter) AddStereo(!goOn);
    }

    public bool Start(Kind k, bool scheduled) => Go(Text.Name(k), ct =>
    {
        var began = DateTime.Now;
        var j = State.For(k);
        Log.Write($"{Text.Name(k)} started{(scheduled ? " (scheduled)" : "")}");
        bool good = false, failed = false;
        string title = null, text;
        try
        {
            var o = k == Kind.Playlists ? PlaylistJob.Run(Settings, Progress, ct) : BackupJob.Run(k, Settings, Progress, ct);
            good = o.Info.Warnings.Count == 0;
            title = Text.Name(k) + (good ? " finished" : " finished with warnings");
            text = good ? $"{Text.Size(o.Info.Bytes)}, {o.Info.Files:N0} files, {Math.Max(1, (int)(DateTime.Now - began).TotalMinutes)} min" : string.Join("\n", o.Info.Warnings.Take(3));
            foreach (var n in o.Info.Notes) Log.Write("Note (the backup is still good; Plex can make this one afresh): " + n);
            foreach (var w in o.Info.Warnings) Log.Write("Warning: " + w);
            Log.Write($"{title}: {o.Folder}" + (good ? $" ({text})" : ""));
            if (good) j.LastGood = began;
        }
        catch (OperationCanceledException) { text = "Cancelled"; Log.Write(Text.Name(k) + " cancelled"); }
        catch (NothingException e)
        {
            good = true;
            text = e.Message;
            if (!scheduled) title = Text.Name(k);       // (asked for by hand: said once; by itself every day: only written down)
            Log.Write($"{Text.Name(k)}: {text}");
        }
        catch (Exception e)
        {
            failed = true;
            title = Text.Name(k) + " failed";
            text = e.Message;
            Log.Write($"{title}: {(e is BackupException ? e.Message : e)}");
        }
        j.LastRun = began; j.Ok = good; j.Message = text;
        if (scheduled)
        {
            j.Since = began;
            // (one that failed is tried twice more, later; one with warnings is there, so it isn't made again)
            j.RetryAt = failed && j.Tries < Waits.Length ? DateTime.Now + Waits[j.Tries] : null;
            j.Tries = j.RetryAt != null ? j.Tries + 1 : 0;
            if (j.RetryAt != null) text += $"\nIt's tried again at {j.RetryAt:h:mm tt}.";
        }
        Store.Save("state.json", State);
        if (title != null && (!good || Settings.NotifySuccess)) Told?.Invoke(title, text, good);
    });

    DateTime stereoAfter = DateTime.MinValue;
    /// <summary>When stereo sound will next start by itself (now or earlier: as soon as it can).</summary>
    public DateTime StereoNext(DateTime now)
    {
        var s = Settings.Stereo;
        if (goOn) return now;
        if (s.Within(now) && now >= stereoAfter) return now;
        var d = s.NextStart(now);
        // (stood back tonight already: next time it's within the hours after that)
        return stereoAfter > now && s.Within(stereoAfter) && stereoAfter < d ? stereoAfter : d;
    }
    bool goOn;                                         // a Start Now that stood back for a backup
    bool BackupDue => Enum.GetValues<Kind>().Any(k => Next(k) is DateTime d && d <= DateTime.Now);

    public void SaveStereo(StereoSettings s)
    {
        var all = Settings.Copy();
        all.Stereo = s;
        stereoAfter = DateTime.MinValue;
        Settings = all;
        Store.Save("settings.json", all);
        Changed?.Invoke();
    }

    /// <summary>Adds stereo tracks until the night's hours are over, or (asked for) until there are none left. A backup
    /// that falls due goes first, after the file being done.</summary>
    public bool AddStereo(bool nightly) => Go("Adding stereo sound", ct =>
    {
        goOn = false;
        var s = Settings.Stereo;
        Log.Write("Adding stereo sound started" + (nightly ? " (nightly)" : ""));
        string title = null, text = "";
        bool good = true, stoodBack = false;
        if (nightly) stereoAfter = s.NextStart(DateTime.Now);       // (once a night, unless it stood back for a backup)
        try
        {
            var r = Stereo.RunAll(s, () => (stoodBack = BackupDue) || nightly && !(Settings.Stereo.On && Settings.Stereo.Within(DateTime.Now)), Progress, ct);
            good = r.failed == 0 && r.note == null;
            text = $"{r.done:N0} done, {(r.failed > 0 ? $"{r.failed:N0} left as they were, " : "")}{r.left:N0} to go" + (r.note == null ? "" : "\n" + r.note);
            if (r.done + r.failed > 0 || r.note != null || !nightly) title = "Stereo sound";
            Log.Write("Adding stereo sound: " + text.Replace("\n", ". ") + (stoodBack ? ". A backup is due, so it goes on after that" : ""));
            if (stoodBack) { title = null; if (nightly) stereoAfter = DateTime.MinValue; else goOn = true; }
        }
        catch (OperationCanceledException) { Log.Write("Adding stereo sound cancelled. The file it was on is as it was."); }
        catch (Exception e)
        {
            title = "Stereo sound couldn't be added"; text = e.Message; good = false;
            if (nightly) stereoAfter = DateTime.Now.AddHours(1);
            Log.Write($"{title}: {(e is BackupException ? e.Message : e)}");
        }
        if (title != null && (!good || Settings.NotifySuccess)) Told?.Invoke(title, text, good);
    });

    public bool Restore(BackupItem b, bool everything, bool registry, bool anyway, Action<string, bool> done) => Go("Restore", ct =>
    {
        Log.Write($"Restore started: {Path.GetFileName(b.Path)} ({(everything ? "everything" : "databases only")})");
        string text;
        bool good = false;
        try
        {
            var r = RestoreJob.Run(b, everything, registry, Progress, ct, anyway);
            good = r.Warning == null;
            text = "Restored." + (r.Warning == null ? "" : "\n\n" + r.Warning)
                 + (r.KeptOld == null ? "" : $"\n\nWhat was there before is kept in:\n{r.KeptOld}\n\nDelete it yourself once you're happy with Plex.");
        }
        catch (OperationCanceledException) { text = "Cancelled. Nothing was changed."; }
        catch (Exception e)
        {
            text = "The restore didn't work.\n\n" + e.Message;
            if (e is not BackupException) Log.Write(e.ToString());
        }
        Log.Write("Restore: " + text.Replace("\n\n", " ").Replace("\n", " "));
        done(text, good);
    });

    /// <summary>Something that ends in an answer for the window: done(answer, or null with what went wrong; null and null when cancelled).</summary>
    public bool Ask<T>(string what, Func<CancellationToken, T> work, Action<T, string> done) where T : class => Go(what, ct =>
    {
        T got = null;
        string wrong = null;
        try { got = work(ct); }
        catch (OperationCanceledException) { }
        catch (Exception e) { wrong = e.Message; Log.Write($"{what}: {(e is BackupException ? e.Message : e)}"); }
        done(got, wrong);
    });

    public bool MakePlaylists(FoundAll found, Action<string, bool> done) => Go("Restoring playlists", ct =>
    {
        string text;
        bool good = false;
        try { (text, good) = PlaylistRestore.Say(PlaylistRestore.Make(found, Progress, ct), Store.PathOf($"playlists-left-out-{DateTime.Now:yyMMdd-HHmmss}.txt")); }
        catch (OperationCanceledException) { text = "Cancelled. Nothing was made."; }
        catch (Exception e)
        {
            text = "The playlists weren't restored.\n\n" + e.Message;
            if (e is not BackupException) Log.Write(e.ToString());
        }
        Log.Write("Restoring playlists: " + text.Replace("\n\n", " ").Replace("\n", " "));
        done(text, good);
    });

    public bool Delete(BackupItem b) => Go("Deleting a backup", ct =>
    {
        try { Backups.Delete(b.Path, Progress, "Deleting " + Path.GetFileName(b.Path) + "…"); Log.Write("Deleted by hand: " + Path.GetFileName(b.Path)); }
        catch (Exception e)
        {
            Log.Write($"Couldn't delete {b.Path}: {e.Message}");
            Told?.Invoke("That backup couldn't be deleted", e.Message, false);
        }
    });

    /// <summary>Exactly these, which the person has just been shown.</summary>
    public bool CleanUp(List<BackupItem> items) => Go("Cleaning up", ct =>
    {
        int failed = Backups.DeleteAll(items, "by Clean Up Now", Progress, ct);
        if (failed > 0) Told?.Invoke("Some old backups couldn't be deleted", "The Activity tab says which, and why.", false);
    });

    /// <summary>At the start: anything the last run was cut short in the middle of.</summary>
    public void ClearUp() => Go("Clearing up", ct =>
    {
        PlexStopped.Resume();
        KeepPlexPause.End();
        Progress.Start("Clearing up…");
        foreach (var f in Settings.Folders(Kind.Playlists)) Backups.ClearUnfinished(f, Progress);
        Stereo.ClearUp();
    });

    bool closing;
    /// <summary>For closing the app by itself: false if something's running, else nothing can start any more.</summary>
    public bool Close() { lock (gate) { if (Busy != null) return false; return closing = true; } }

    /// <summary>It isn't closing after all.</summary>
    public void Reopen() { lock (gate) closing = false; }

    /// <summary>The next thing that'll start by itself, or null.</summary>
    public DateTime? NextJob(DateTime now)
    {
        var all = Enum.GetValues<Kind>().Select(Next).ToList();
        if (goOn || Settings.Stereo.On) all.Add(StereoNext(now));
        return all.Min();
    }

    bool Go(string what, Action<CancellationToken> work)
    {
        CancellationToken ct;
        lock (gate)
        {
            if (Busy != null || closing) return false;
            Busy = what;
            JobBegan = DateTime.Now;
            stop = new CancellationTokenSource();
            ct = stop.Token;
        }
        new Thread(() =>
        {
            SetThreadExecutionState(0x80000001);            // (the PC doesn't go to sleep part way through)
            try { work(ct); }
            catch (Exception e) { Log.Write(what + ": " + e); }
            finally
            {
                SetThreadExecutionState(0x80000000);
                Progress.Start("");
                LastBusy = DateTime.Now;
                Busy = null;
                Changed?.Invoke();
            }
        }) { IsBackground = true, Name = what }.Start();
        Changed?.Invoke();
        return true;
    }

    public bool Cancelling => Busy != null && stop?.IsCancellationRequested == true;
    /// <summary>Deleting just one isn't: it can't be brought back, and half of it is no use.</summary>
    public bool CanCancel => Busy is not (null or "Deleting a backup" or "Clearing up");
    public void Cancel() => stop?.Cancel();
}

using Microsoft.Win32;

namespace PlexBackupApp;

static class Program
{
    static readonly string Id = "PlexBackup" + (Env.IsTest ? "Test" : "");

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--quit")) return QuitRunning();
        if (args.Contains(Handover.Flag)) return Handover.Run(Id + "Running", Stuck);
        using var one = new Mutex(true, Id + "Running", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Id + "Show");
        if (!first) { if (!args.Contains(Handover.Updated)) show.Set(); return 0; }     // (already running: its window comes up)
        ApplicationConfiguration.Initialize();
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Id + "Quit");
        using var refused = new EventWaitHandle(false, EventResetMode.AutoReset, Id + "Refused");
        Application.Run(new Tray(show, quit, refused, args.Contains("--hidden"), args.Contains(Handover.Updated)));
        return 0;
    }

    /// <summary>An update went wrong and the app won't start again, so it can't say so itself: a notification, no window.</summary>
    static void Stuck(string text)
    {
        if (Env.NoIcon) return;
        using var icon = new NotifyIcon { Icon = new Icon(typeof(Program).Assembly.GetManifestResourceStream("app.ico"), SystemInformation.SmallIconSize), Text = "Plex Server Extension", Visible = true };
        icon.ShowBalloonTip(20_000, "Plex Server Extension", text.Length > 250 ? text[..249] + "…" : text, ToolTipIcon.Warning);
        for (var until = DateTime.Now.AddSeconds(20); DateTime.Now < until; Thread.Sleep(50)) Application.DoEvents();
    }

    static bool Running { get { if (!Mutex.TryOpenExisting(Id + "Running", out var m)) return false; m.Dispose(); return true; } }

    /// <summary>--quit, which Setup uses: closes the Plex Server Extension that's running, unless it's busy. 0: it's closed (or
    /// wasn't running). 2: it's busy, and goes on. 3: it didn't answer (one from before 1.3.0 can't).</summary>
    static int QuitRunning()
    {
        if (!Running) return 0;
        if (!EventWaitHandle.TryOpenExisting(Id + "Quit", out var quit) || !EventWaitHandle.TryOpenExisting(Id + "Refused", out var refused)) return Running ? 3 : 0;
        refused.Reset();
        quit.Set();
        // (these are let go of as it ends, or they'd outlive it)
        for (var until = DateTime.Now.AddSeconds(20); DateTime.Now < until;)
        {
            if (refused.WaitOne(100)) return 2;
            if (!Running) { Thread.Sleep(700); return 0; }      // (and its file is free)
        }
        return 3;
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Env.RunValue) != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(Env.RunValue, $"\"{Environment.ProcessPath}\" --hidden");
            else k.DeleteValue(Env.RunValue, false);
        }
    }
}

class Tray : ApplicationContext
{
    readonly Runner runner = new();
    readonly Updates updates = new();
    readonly NotifyIcon icon;
    readonly MainForm form;
    readonly System.Windows.Forms.Timer clock = new() { Interval = Env.IsTest ? 2_000 : 20_000 };

    public Tray(EventWaitHandle show, EventWaitHandle quit, EventWaitHandle refused, bool hidden, bool updated)
    {
        var picture = new Icon(typeof(Program).Assembly.GetManifestResourceStream("app.ico"));
        form = new MainForm(runner, updates, Quit, TryUpdate) { Icon = picture };
        Theme.Watch(form);
        _ = form.Handle;                        // (made now, so other threads can reach it while it's hidden)
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Plex Server Extension", null, (_, _) => form.Open()).Font = new Font(menu.Font, FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        var full = menu.Items.Add("Back Up Everything Now", null, (_, _) => runner.Start(Kind.Full, false));
        var db = menu.Items.Add("Back Up Databases Now", null, (_, _) => runner.Start(Kind.Database, false));
        var lists = menu.Items.Add("Back Up Playlists Now", null, (_, _) => runner.Start(Kind.Playlists, false));
        var cancel = menu.Items.Add("Cancel", null, (_, _) => runner.Cancel());
        menu.Items.Add(new ToolStripSeparator());
        var keep = new ToolStripMenuItem("Keep Plex Running", null, (_, _) => form.SetKeepPlex(!runner.Settings.KeepPlex));
        menu.Items.Add(keep);
        menu.Items.Add(new ToolStripSeparator());
        var look = menu.Items.Add("Check for Updates", null, (_, _) => CheckForUpdates());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        Theme.On(menu);
        menu.Opening += (_, _) =>
        {
            full.Enabled = db.Enabled = runner.Busy == null && runner.Settings.Ready;
            lists.Enabled = full.Enabled && !Runner.Handled(Kind.Playlists);
            lists.Text = Runner.Handled(Kind.Playlists) ? "Playlists: StormAmp Backs These Up" : "Back Up Playlists Now";
            // (not there when this copy doesn't update itself: Developer Mode, or run from a build folder)
            var u = updates.State;
            look.Visible = updates.WhyNot == null;
            look.Enabled = !updates.Looking;
            look.Text = updates.Looking ? "Checking for Updates…" : u.Available is { Ready: true } a ? $"Install {a.Version}…" : "Check for Updates";
            bool storm = KeepAlive.StormAmpKeepsIt;
            keep.Enabled = !storm;
            keep.Checked = storm || runner.Settings.KeepPlex;
            keep.Text = storm ? "Keep Plex Running: StormAmp Does This" : "Keep Plex Running";
            cancel.Visible = runner.CanCancel;
            cancel.Enabled = !runner.Cancelling;
            cancel.Text = runner.Cancelling ? "Cancelling…" : "Cancel";
        };
        icon = new NotifyIcon { Icon = new Icon(picture, SystemInformation.SmallIconSize), Text = "Plex Server Extension", ContextMenuStrip = menu, Visible = !Env.NoIcon };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) form.Open(); };
        icon.BalloonTipClicked += (_, _) => { form.Open(); if (aboutUpdate && !Asking) form.OpenUpdates(); };
        runner.Told += (title, text, good) => form.BeginInvoke(() => Balloon(title, text, good, false));
        updates.Told += (title, text, good) => form.BeginInvoke(() => Balloon(title, text, good, true));
        runner.Changed += () => form.BeginInvoke(Tip);
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => { try { form.BeginInvoke(form.Open); } catch (InvalidOperationException) { } }, null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => { try { form.BeginInvoke(() => { if (!QuitIfIdle()) refused.Set(); }); } catch (InvalidOperationException) { } }, null, -1, false);
        clock.Tick += (_, _) => { runner.Tick(DateTime.Now); updates.Tick(DateTime.Now); TryUpdate(); Tip(); };
        clock.Start();
        Log.Write("Plex Server Extension started");
        runner.ClearUp();
        new KeepAlive(() => runner.Settings.KeepPlex).Watch();
        Tip();
        if (!hidden || !runner.Settings.Ready && !updated) form.Open();
        form.BeginInvoke(() => Handover.SayUp(updates.MineText));       // (run once the app's answering: what an update waits for)
        if (!updated) Handover.Tidy();
    }

    bool aboutUpdate;
    void Balloon(string title, string text, bool good, bool update)
    {
        aboutUpdate = update;
        icon.ShowBalloonTip(10_000, title, text.Length == 0 ? " " : text.Length > 250 ? text[..249] + "…" : text, good ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    void CheckForUpdates()
    {
        if (updates.State.Available is { Ready: true }) { form.Open(); if (!Asking) form.OpenUpdates(); return; }
        Task.Run(() =>
        {
            updates.LookAndFetch(say: false);
            form.BeginInvoke(() => Balloon("Plex Server Extension", updates.Found(), true, updates.State.Available != null));
        });
    }

    /// <summary>A question is open, which disables the window behind it.</summary>
    bool Asking => !IsWindowEnabled(form.Handle) || Application.OpenForms.Cast<Form>().Any(f => f.Modal);

    /// <summary>Installs an update, or goes back, if that's wanted and nothing's in the way: the updater's started, and this closes.</summary>
    void TryUpdate()
    {
        var now = DateTime.Now;
        var what = updates.Now(now, form.Visible, runner.Busy != null || KeepAlive.Held, runner.LastBusy, runner.NextJob(now));
        if (what == Updates.Want.Nothing || Asking || !runner.Close()) return;
        try { updates.Start(what); }
        catch (Exception e)
        {
            runner.Reopen();
            Log.Write("Updates: " + e.Message);
            Balloon("The update didn't start", e.Message, false, true);
            return;
        }
        icon.Visible = false;
        ExitThread();
    }

    void Tip()
    {
        string t = "Plex Server Extension";
        if (runner.Busy != null) t += "\n" + runner.Busy + " running";
        else if (!runner.Settings.Ready) t += "\nNot set up yet";
        else
        {
            var bad = Enum.GetValues<Kind>().Where(k => !Runner.Handled(k) && runner.State.For(k) is { LastRun: not null, Ok: false }).ToList();
            var next = Enum.GetValues<Kind>().Select(runner.Next).Where(d => d != null).Min();
            if (bad.Count > 0) t += "\nLast " + Text.Name(bad[0]).ToLower() + " wasn't good";
            t += next == null ? "\nNothing scheduled" : "\nNext Backup: " + Text.When(next);
        }
        icon.Text = t.Length > 127 ? t[..127] : t;
    }

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);

    /// <summary>For Setup. Busy: a job's running, or a question is open (which disables the window behind it).</summary>
    bool QuitIfIdle()
    {
        if (Asking || !runner.Close()) return false;
        icon.Visible = false;
        Log.Write("Plex Server Extension closed by its setup");
        ExitThread();
        return true;
    }

    void Quit()
    {
        if (runner.Busy != null)
        {
            if (Msg.Show(form.Visible ? form : null, $"{runner.Busy} is still running. Stop it and quit?", "Plex Server Extension", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            runner.Cancel();
            form.Cursor = Cursors.WaitCursor;
            // (a stopped Plex is started again before it goes; anything left over is cleared at the next start)
            for (var until = DateTime.Now.AddMinutes(2); runner.Busy != null && DateTime.Now < until; Thread.Sleep(50)) Application.DoEvents();
        }
        icon.Visible = false;
        Log.Write("Plex Server Extension closed");
        ExitThread();
    }
}

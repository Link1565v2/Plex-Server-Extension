using System.Diagnostics;

namespace PlexBackupApp;

partial class MainForm : Form
{
    const int JobsTab = 1, BackupsTab = 2, StereoTab = 3, SettingsTab = 4, ActivityTab = 5;
    readonly Runner runner;
    readonly Updates updates;
    readonly Action quit, tryUpdate;
    readonly Tabs tabs = new() { Dock = DockStyle.Fill, Padding = new Point(14, 6) };
    readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };

    public MainForm(Runner runner, Updates updates, Action quit, Action tryUpdate)
    {
        this.runner = runner;
        this.updates = updates;
        this.tryUpdate = tryUpdate;
        this.quit = quit;
        Text = "StormKeeper";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(820, 720);
        MinimumSize = new Size(700, 540);
        StartPosition = FormStartPosition.CenterScreen;
        tabs.TabPages.Add(StatusPage());
        tabs.TabPages.Add(JobsPage());
        tabs.TabPages.Add(BackupsPage());
        tabs.TabPages.Add(StereoPage());
        tabs.TabPages.Add(SettingsPage());
        tabs.TabPages.Add(ActivityPage());
        Controls.Add(tabs);
        Controls.Add(busyBox);          // (below the tabs, so it shows on every page)
        Theme.On(this);
        Theme.Changed += Fill;
        tabs.SelectedIndexChanged += (_, _) => Fill();
        refresh.Tick += (_, _) => { if (Visible) Live(); };
        refresh.Start();
        Log.Added += line => { if (IsHandleCreated) try { BeginInvoke(() => { if (Visible && tabs.SelectedIndex == ActivityTab) log.AppendText(line + Environment.NewLine); }); } catch (InvalidOperationException) { } };
        runner.Changed += () => { if (IsHandleCreated) BeginInvoke(Fill); };
        updates.Changed += () => { if (IsHandleCreated) BeginInvoke(SayUpdates); };
    }

    public void Open()
    {
        if (!Visible) { if (!runner.Settings.Ready) tabs.SelectedIndex = SettingsTab; LoadSettings(); LoadStereo(); }
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        Fill();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }     // (it goes on in the tray)
        base.OnFormClosing(e);
    }

    void Fill()
    {
        if (!Visible) return;
        FillStatus();
        if (tabs.SelectedIndex == BackupsTab) FillBackups();
        if (tabs.SelectedIndex == JobsTab) { jobsShown = new(); FillJobs(); }
        if (tabs.SelectedIndex == StereoTab) { FillStereo(); FillLibraries(); }
        if (tabs.SelectedIndex == ActivityTab) { log.Text = Log.Tail(); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }
        Live();
    }

    static Button Btn(string text, Action click) { var b = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 4, 8, 4) }; b.Click += (_, _) => click(); return b; }
    static Label Lbl(string text, bool bold = false, float size = 9.5f) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4), Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size) };
    static TabPage Page(string name) => new(name) { Padding = new Padding(16), UseVisualStyleBackColor = true };
    static Color Good => Theme.Good;
    static Color Bad => Theme.Bad;
    static Color Quiet => Theme.Quiet;

    // ------------------------------------------------------------ Status
    readonly Dictionary<Kind, (Label last, Label next, Button go)> cards = new();
    readonly Label stage = Lbl(""), plex = Lbl("");
    readonly Bar bar = new() { Dock = DockStyle.Top, Height = 14 };
    readonly Panel busyBox = new() { Dock = DockStyle.Bottom, Height = 104, Padding = new Padding(16, 6, 16, 6), Visible = false };
    Button cancel;

    TabPage StatusPage()
    {
        var page = Page("Status");
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (k, title, what) in new[] {
            (Kind.Full, "Everything", "Plex's whole data folder: databases, posters, metadata and settings."),
            (Kind.Database, "Databases", "Your libraries, watch history and playlists. Small and quick."),
            (Kind.Playlists, "Playlists", "Your playlists, each saved as a file.") })
        {
            var card = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2, Margin = new Padding(0, 0, 0, 18) };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var words = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, Margin = Padding.Empty };
            var about = Lbl(what); about.Tag = "quiet";
            Label last = Lbl(""), next = Lbl("");
            foreach (var l in new[] { about, last, next }) { l.Margin = new Padding(0, 1, 0, 1); l.MaximumSize = new Size(560, 0); }
            words.Controls.AddRange(new Control[] { Lbl(title, true, 12f), about, last, next });
            words.SizeChanged += (_, _) => { foreach (var l in new[] { about, last, next }) l.MaximumSize = new Size(Math.Max(200, words.Width - 10), 0); };
            var go = Btn("Back Up Now", () => { if (k == Kind.Playlists && Runner.Handled(k)) OpenStormAmp(); else if (Ready()) runner.Start(k, false); });
            go.Anchor = AnchorStyles.Right;
            card.Controls.Add(words, 0, 0);
            card.Controls.Add(go, 1, 0);
            cards[k] = (last, next, go);
            grid.Controls.Add(card);
        }
        plex.Tag = "quiet";
        plex.MaximumSize = new Size(760, 0);
        grid.Controls.Add(plex);

        cancel = Btn("Cancel", () => { runner.Cancel(); Live(); });
        var inner = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        inner.Controls.Add(cancel);
        stage.Dock = DockStyle.Top; stage.AutoSize = false; stage.Height = 26;
        busyBox.Controls.Add(inner); busyBox.Controls.Add(bar); busyBox.Controls.Add(stage);
        page.Controls.Add(grid);
        return page;
    }

    bool Ready()
    {
        if (runner.Settings.Ready) return true;
        tabs.SelectedIndex = SettingsTab;
        Msg.Show(this, "Choose a backup folder first, then Save.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    static void OpenStormAmp() => Process.Start(new ProcessStartInfo(StormAmp.Url) { UseShellExecute = true })?.Dispose();

    void FillStatus()
    {
        string storm = StormAmp.Folder;
        foreach (var (k, c) in cards)
        {
            if (k == Kind.Playlists && storm != null)
            {
                var (good, text) = StormAmp.Report(storm);
                c.last.Text = text;
                c.last.ForeColor = good ? Good : Bad;
                c.next.Text = "To restore one: in StormAmp, turn on Edit Mode and choose Import…";
                c.go.Text = "Open StormAmp";
                c.go.Enabled = true;
                continue;
            }
            var j = runner.State.For(k);
            c.last.Text = j.LastRun == null ? "Last: never" : $"Last: {Text_(j.LastRun)}. {j.Message.Replace("\n", " ")}"
                + (!j.Ok && j.LastGood != null ? $" Last good one: {Text_(j.LastGood)}." : "");
            c.last.ForeColor = j.LastRun == null ? Quiet : j.Ok ? Good : Bad;
            var next = runner.Next(k);
            c.next.Text = !runner.Settings.Ready ? "Next Backup: choose a backup folder in Settings first" : next == null ? "Next Backup: not scheduled"
                : next < DateTime.Now ? "Next Backup: was missed, so it starts in a few minutes" : "Next Backup: " + Text_(next);
            c.go.Text = "Back Up Now";
            c.go.Enabled = runner.Busy == null;
        }
        plex.Text = Plex.Found ? $"Plex's data folder: {Plex.DataFolder}" : $"Plex's library wasn't found in {Plex.DataFolder}. If Plex is in Docker, it needs StormKeeper's Docker version, not this one.";
        plex.ForeColor = Plex.Found ? Quiet : Bad;
    }

    static string Text_(DateTime? d) => PlexBackupApp.Text.When(d);

    void Live()
    {
        if (tabs.SelectedIndex == JobsTab) FillJobs();
        string busy = runner.Busy;
        if (busy != null)
        {
            var p = runner.Progress;
            long done = p.Done, total = p.Total;
            string how = total <= 0 || p.Plain ? "" : p.Counting ? $"  {done:N0} of {total:N0} files" : $"  {PlexBackupApp.Text.Size(done)} of {PlexBackupApp.Text.Size(total)}";
            // (what's being deleted is finished; anything else stops as soon as it can)
            string stopping = !runner.Cancelling ? "" : p.Counting && p.Stage.StartsWith("Deleting") ? "Cancelled, stopping after this one. " : "Cancelling… ";
            stage.Text = stopping + (stopping == "" ? busy + ": " : "") + p.Stage + how;
            cancel.Visible = runner.CanCancel;
            cancel.Enabled = !runner.Cancelling;
            cancel.Text = runner.Cancelling ? "Cancelling…" : "Cancel";
            bar.Busy = total <= 0;
            if (total > 0) bar.Value = (int)Math.Clamp(done * 1000 / total, 0, 1000);
        }
        busyBox.Visible = busy != null;
        restore.Enabled = delete.Enabled = busy == null && list.SelectedItems.Count == 1;
        openOne.Enabled = list.SelectedItems.Count == 1;
        import.Enabled = busy == null;
    }

    // ------------------------------------------------------------ Backups
    readonly ListView list = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill };
    Button restore, delete, openOne, import;

    TabPage BackupsPage()
    {
        var page = Page("Backups");
        foreach (var (t, w) in new[] { ("Made", 190), ("What", 130), ("Size", 80), ("How It Went", 340) }) list.Columns.Add(t, w);
        restore = Btn("Restore…", DoRestore);
        openOne = Btn("Open Folder", () => Process.Start("explorer.exe", $"\"{Picked.Path}\"")?.Dispose());
        delete = Btn("Delete…", () =>
        {
            var b = Picked;
            if (Msg.Show(this, $"Delete this backup for good? It doesn't go to the Recycle Bin, so it can't be undone.\n\n{b.Path}", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes) runner.Delete(b);
        });
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        import = Btn("Playlists From Files…", ImportPlaylists);
        row.Controls.AddRange(new Control[] { restore, openOne, delete, import, Btn("Clean Up Now…", CleanUpNow) });
        list.SelectedIndexChanged += (_, _) => Live();
        page.Controls.Add(list);
        page.Controls.Add(row);
        return page;
    }

    static string Names(IEnumerable<BackupItem> items)
    {
        var all = items.OrderByDescending(b => b.When).ToList();
        return string.Join("\n", all.Take(12).Select(b => $"•  {PlexBackupApp.Text.Name(b.Kind)}, {b.When:d MMM yyyy}{(b.Ours ? "" : " (external method)")}")) + (all.Count > 12 ? $"\n…and {all.Count - 12} more" : "");
    }

    void CleanUpNow()
    {
        if (!Ready() || runner.Busy != null) return;
        var s = runner.Settings;
        // (playlist backups made another way are never cleaned up, here or by themselves)
        var extra = Enum.GetValues<Kind>().SelectMany(k => Backups.Extra(s.Folders(k), k, s.Keep(k), k != Kind.Playlists && s.CleanAccess)).ToList();
        if (extra.Count == 0) { Msg.Show(this, "There's nothing to clean up: no more backups than Settings says to keep." + (s.CleanAccess ? "" : "\n\nBackups made by external method aren't counted. You can change that in Settings."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (Msg.Show(this, $"Delete {(extra.Count == 1 ? "this old backup" : $"these {extra.Count} old backups")} for good? They don't go to the Recycle Bin, so it can't be undone.\n\n{Names(extra)}", "Clean Up Now", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            runner.CleanUp(extra);
    }

    BackupItem Picked => (BackupItem)list.SelectedItems[0].Tag;

    int filling;
    /// <summary>The folder is read off the window's own thread: a share that can't be reached takes a long time to say so.</summary>
    void FillBackups()
    {
        int mine = ++filling;
        var s = runner.Settings;
        Task.Run(() =>
        {
            List<BackupItem> all;
            try { all = Backups.List(s).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("The backups couldn't be listed: " + e.Message); all = new(); }
            try { BeginInvoke(() => { if (mine == filling && !IsDisposed) FillBackups(all); }); }
            catch (InvalidOperationException) { }       // (the window's gone)
        });
    }

    void FillBackups(List<BackupItem> all)
    {
        string was = list.SelectedItems.Count == 1 ? Picked.Path : null;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var b in all)
        {
            var i = new ListViewItem(new[] { b.When.ToString("ddd d MMM yyyy, h:mm tt"), PlexBackupApp.Text.Name(b.Kind), b.Info == null ? "" : PlexBackupApp.Text.Size(b.Info.Bytes), b.Status }) { Tag = b };
            if (b.Info?.Warnings.Count > 0) i.ToolTipText = string.Join("\n", b.Info.Warnings);
            if (b.Path == was) i.Selected = true;
            list.Items.Add(i);
        }
        list.ShowItemToolTips = true;
        list.EndUpdate();
    }

    // ---- playlists: choose them, find them, ask about the unsure ones, make them
    void ImportPlaylists()
    {
        if (StormAmp.Folder != null && !ToStormAmp("StormAmp is installed, and it restores music playlists: turn on Edit Mode there and choose Import…, which has its own backups and takes any CSV or M3U file.\n\nOpen StormAmp? (No: choose files here, for film and TV playlists.)")) return;
        using var d = new OpenFileDialog { Title = "Playlists to Restore", Multiselect = true, Filter = "Playlists (*.csv;*.m3u;*.m3u8)|*.csv;*.m3u;*.m3u8" };
        if (d.ShowDialog(this) == DialogResult.OK) { var files = d.FileNames; PickFrom(ct => Matcher.Read(files, ct)); }
    }

    /// <summary>False once it's been dealt with: StormAmp opened, or nothing wanted.</summary>
    bool ToStormAmp(string text)
    {
        var r = Msg.Show(this, text, "Restore Playlists", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
        if (r == DialogResult.Yes) OpenStormAmp();
        return r == DialogResult.No;
    }

    void PickFrom(Func<CancellationToken, List<SavedPlaylist>> read) => runner.Ask("Restoring playlists", read, (lists, wrong) => AfterJob(() =>
    {
        if (lists == null) { Sorry(wrong); return; }
        var bad = lists.Where(l => l.Error != null).ToList();
        if (bad.Count > 0) Msg.Show(this, "These couldn't be read:\n\n" + string.Join("\n", bad.Take(10).Select(l => $"•  {Path.GetFileName(l.File)}: {l.Error}")), "Restore Playlists", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        lists = lists.Where(l => l.Error == null && l.Items > 0).ToList();
        string extra = "";
        if (StormAmp.Folder != null && lists.RemoveAll(l => l.Type == "audio") is int music and > 0)
        {
            string say = $"{music} music playlist{(music == 1 ? " isn't" : "s aren't")} shown: StormAmp is installed, so restore {(music == 1 ? "it" : "them")} there (Edit Mode, Import…).";
            if (lists.Count == 0) { if (Msg.Show(this, say.Replace(" isn't shown", " here").Replace(" aren't shown", " here") + "\n\nOpen StormAmp?", "Restore Playlists", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) OpenStormAmp(); return; }
            extra = "\n\n" + say;
        }
        if (lists.Count == 0) { Sorry("There are no playlists in there to restore."); return; }
        using var d = new PickPlaylists(lists, extra, Font);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var pick = d.Picked;
        runner.Ask("Restoring playlists", ct => PlaylistRestore.Find(pick, runner.Progress, ct), (found, bad2) => AfterJob(() =>
        {
            if (found == null) { Sorry(bad2); return; }
            if (found.Lists.Any(l => l.Entries.Any(e => e.Status == "review")))
            {
                using var r = new ReviewMatches(found, Font);
                if (r.ShowDialog(this) != DialogResult.OK) return;
            }
            runner.MakePlaylists(found, (text, good) => AfterJob(() => Msg.Show(this, text, "Restore Playlists", MessageBoxButtons.OK, good ? MessageBoxIcon.Information : MessageBoxIcon.Warning)));
        }));
    }));

    void Sorry(string wrong) { if (wrong != null) Msg.Show(this, wrong, "Restore Playlists", MessageBoxButtons.OK, MessageBoxIcon.Warning); }

    /// <summary>On the window's own thread, once the job that's calling is quite finished (so another can start).</summary>
    void AfterJob(Action then) => BeginInvoke(async () =>
    {
        while (runner.Busy != null) await Task.Delay(50);
        Open();
        then();
    });

    void DoRestore()
    {
        var b = Picked;
        if (b.Kind == Kind.Playlists) { PickFrom(ct => PlaylistRestore.In(b, ct)); return; }
        bool full = RestoreJob.Source(b, true) != null;
        if (RestoreJob.Source(b, false) == null) { Msg.Show(this, "That backup has no Plex library database in it, so it can't be restored.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        using var d = new Form { Text = "Restore", Font = Font, AutoScaleMode = AutoScaleMode.Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16) };
        var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Location = new Point(16, 16) };
        var dbOnly = new RadioButton { Text = "Databases only (libraries, watch history, playlists)", AutoSize = true, Checked = true };
        var all = new RadioButton { Text = "Everything in Plex's data folder", AutoSize = true, Enabled = full };
        var reg = new CheckBox { Text = "Plex's settings in the registry too", AutoSize = true, Enabled = false, Margin = new Padding(22, 3, 3, 3) };
        all.CheckedChanged += (_, _) => { reg.Enabled = reg.Checked = all.Checked && File.Exists(Path.Combine(b.Path, Backups.RegFile)); };
        var anyway = new CheckBox { Text = "Go ahead even if the check finds a fault in the library", AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        var note = Lbl("Anything Plex has recorded since this backup won't be in it. The backup is copied and checked first; then Plex closes for a moment while the two are swapped. What's there now is kept beside it, so you can go back.");
        note.MaximumSize = new Size(520, 0);
        var go = Btn("Restore", () => d.DialogResult = DialogResult.OK);
        var no = Btn("Cancel", () => d.DialogResult = DialogResult.Cancel);
        var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        row.Controls.AddRange(new Control[] { go, no });
        f.Controls.AddRange(new Control[] { Lbl($"The backup from {b.When:dddd d MMMM yyyy, h:mm tt}", true, 11f), dbOnly, all, reg, anyway, note, row });
        d.Controls.Add(f);
        d.CancelButton = no;
        Theme.On(d);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        runner.Restore(b, all.Checked, reg.Checked, anyway.Checked, (text, good) => BeginInvoke(() => { Open(); Msg.Show(this, text, "Restore", MessageBoxButtons.OK, good ? MessageBoxIcon.Information : MessageBoxIcon.Warning); }));
        tabs.SelectedIndex = 0;
    }

    // ------------------------------------------------------------ Settings
    readonly TextBox folder = new() { Width = 440, Margin = new Padding(0, 6, 8, 4) };
    readonly Dictionary<Kind, (ComboBox repeat, ComboBox day, TimeBox time, NumericUpDown keep)> plans = new();
    readonly CheckBox stopPlex = Chk("Stop Plex while copying"), dated = Chk("Plex's own dated database copies"), cache = Chk("Cache and update downloads"),
        cleanAccess = Chk("Clean up old backups made by external method too (they count towards the number kept)"), logs = Chk("Logs and crash reports"), startup = Chk("Start StormKeeper with Windows (in the tray)"), notify = Chk("Show a notification when a backup finishes (one that goes wrong always does)");
    readonly CheckBox keepPlex = Chk("Keep Plex running");
    readonly Label stormNote = Lbl(""), chosen = Lbl(""), keepPlexNote = Lbl("");
    readonly TextBox listFolder = new() { Width = 440, Margin = new Padding(0, 6, 8, 4), PlaceholderText = "In the backup folder, with the others" };
    readonly CheckBox asCsv = Chk("CSV files (these say the most, so they're the best to restore from)"), asM3u = Chk("M3U8 files (most music players can open these)");
    FlowLayoutPanel listRow, chosenRow;
    Dictionary<string, bool> picks = new();
    bool picksNew = true;

    static CheckBox Chk(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
    static readonly string[] Repeats = { "Never", "Every day", "Every week", "Every month" };

    TabPage SettingsPage()
    {
        var page = Page("Settings");
        var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        void Browse(FlowLayoutPanel to, TextBox box, string what)
        {
            to.Controls.Add(box);
            to.Controls.Add(Btn("Browse…", () =>
            {
                using var d = new FolderBrowserDialog { InitialDirectory = box.Text == "" ? folder.Text : box.Text, Description = what, UseDescriptionForTitle = true };
                if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
            }));
        }
        Browse(row, folder, "Where the backups go");
        f.Controls.Add(Lbl("Backup Folder", true, 11f));
        f.Controls.Add(row);

        f.Controls.Add(Lbl("When", true, 11f));
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 5, Margin = Padding.Empty };
        foreach (var h in new[] { "", "How often", "Day", "Time", "Keep the newest" }) grid.Controls.Add(Lbl(h));
        foreach (var (k, name) in new[] { (Kind.Full, "Everything"), (Kind.Database, "Databases"), (Kind.Playlists, "Playlists") })
        {
            var repeat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            repeat.Items.AddRange(Repeats);
            var day = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            var time = new TimeBox { Width = 100 };
            var keep = new NumericUpDown { Minimum = 1, Maximum = 999, Width = 70 };
            repeat.SelectedIndexChanged += (_, _) =>
            {
                int was = Math.Max(0, day.SelectedIndex);
                day.Items.Clear();
                day.Items.AddRange(Enum.GetNames<DayOfWeek>().Select(d => repeat.SelectedIndex == 3 ? "First " + d : d).ToArray());
                day.SelectedIndex = was;
                day.Enabled = repeat.SelectedIndex >= 2 && repeat.Enabled;
                time.Enabled = repeat.SelectedIndex >= 1 && repeat.Enabled;
            };
            foreach (Control c in new Control[] { Lbl(name), repeat, day, time, keep }) { c.Margin = new Padding(0, 4, 12, 4); grid.Controls.Add(c); }
            plans[k] = (repeat, day, time, keep);
        }
        f.Controls.Add(grid);
        stormNote.Tag = "quiet";
        stormNote.MaximumSize = new Size(700, 0);
        f.Controls.Add(stormNote);
        var keepNote = Lbl("Older ones are deleted by themselves, only after a good new backup. One that's missed while the PC is off runs when it's next on.");
        keepNote.Tag = "quiet"; keepNote.MaximumSize = new Size(700, 0);
        f.Controls.Add(keepNote);
        f.Controls.Add(cleanAccess);

        f.Controls.Add(Lbl("How", true, 11f));
        f.Controls.Add(stopPlex);
        var stopNote = Lbl("It isn't needed: the databases are copied safely while Plex runs, so no one's watching is interrupted. If you do stop it, StormAmp's Keep Plex Running is paused until the copy is done.");
        stopNote.Tag = "quiet"; stopNote.MaximumSize = new Size(680, 0); stopNote.Margin = new Padding(20, 0, 0, 6);
        f.Controls.Add(stopNote);
        f.Controls.Add(Lbl("Include in a backup of everything:"));
        foreach (var c in new[] { dated, cache, logs }) { c.Margin = new Padding(20, 2, 0, 2); f.Controls.Add(c); }

        f.Controls.Add(Lbl("Playlist Backups", true, 11f));
        f.Controls.Add(Lbl("Folder, if they're to have their own:"));
        listRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        Browse(listRow, listFolder, "Where the playlist backups go");
        f.Controls.Add(listRow);
        f.Controls.Add(asCsv);
        f.Controls.Add(asM3u);
        chosenRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        chosenRow.Controls.Add(Btn("Choose Playlists…", ChooseLists));
        chosen.Margin = new Padding(0, 11, 0, 4);
        chosenRow.Controls.Add(chosen);
        f.Controls.Add(chosenRow);

        f.Controls.Add(Lbl("Plex", true, 11f));
        f.Controls.Add(keepPlex);
        keepPlexNote.Tag = "quiet"; keepPlexNote.MaximumSize = new Size(680, 0); keepPlexNote.Margin = new Padding(20, 0, 0, 6);
        f.Controls.Add(keepPlexNote);

        f.Controls.Add(Lbl("This App", true, 11f));
        f.Controls.Add(startup);
        f.Controls.Add(notify);

        f.Controls.Add(Lbl("Updates", true, 11f));
        var updateRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        updateRow.Controls.Add(Btn("Updates…", OpenUpdates));
        updateNote.Margin = new Padding(0, 11, 0, 4); updateNote.MaximumSize = new Size(560, 0);
        updateRow.Controls.Add(updateNote);
        f.Controls.Add(updateRow);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(Btn("Save", SaveSettings));
        buttons.Controls.Add(Btn("Undo Changes", LoadSettings));
        page.Controls.Add(f);
        page.Controls.Add(buttons);
        return page;
    }

    readonly Label updateNote = Lbl("");
    void SayUpdates()
    {
        var s = updates.State;
        updateNote.Text = $"Version {updates.MineText}. " + (s.Developer ? "Developer Mode is on, so releases aren't looked for or installed." : s.Available is Release a ? $"{a.Version} is {(a.Ready ? "ready to install" : "out")}." : UpdatesDialog.Short(s.Mode));
    }

    /// <summary>What's chosen there counts at once: Save is only for the rest of the page.</summary>
    public void OpenUpdates()
    {
        using (var d = new UpdatesDialog(updates, () => runner.Busy, Font)) d.ShowDialog(this);
        SayUpdates();
        tryUpdate();        // (Install Now closes it: nothing may be open when the app goes)
    }

    /// <summary>From the tray's menu: at once, without touching anything else being changed in Settings.</summary>
    public void SetKeepPlex(bool yes)
    {
        var s = runner.Settings.Copy();
        s.KeepPlex = keepPlex.Checked = yes;
        runner.SaveSettings(s);
        Log.Write("Keep Plex Running turned " + (yes ? "on" : "off"));
    }

    void ChooseLists()
    {
        bool began = runner.Ask("Reading the playlists", ct =>
        {
            using var plex = new PlexApi();
            runner.Progress.Start("Reading the playlists…");
            return plex.All("/playlists", ct).Select(l => (PlexApi.Get(l, "ratingKey"), PlexApi.Get(l, "title"), int.TryParse(PlexApi.Get(l, "leafCount"), out int n) ? n : 0)).ToList();
        }, (lists, wrong) => AfterJob(() =>
        {
            if (lists == null) { if (wrong != null) Msg.Show(this, wrong, "Choose Playlists", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (lists.Count == 0) { Msg.Show(this, "Plex has no playlists.", "Choose Playlists", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using var d = new ChoosePlaylists(lists, id => picks.TryGetValue(id, out bool yes) ? yes : picksNew, picksNew, Font);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            (picks, picksNew) = (d.Picks(picks), d.New);
            SayChosen();
        }));
        if (!began) Msg.Show(this, $"{runner.Busy ?? "Something"} is running. Try again when it's finished.", "Choose Playlists", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void SayChosen()
    {
        int yes = picks.Count(p => p.Value), no = picks.Count - yes;
        chosen.Text = picks.Count == 0 ? "All of them, and any made later" : $"{yes} chosen, {no} left out, " + (picksNew ? "and any made later" : "and none made later");
    }

    void LoadSettings()
    {
        var s = runner.Settings;
        folder.Text = s.Folder;
        bool storm = Runner.Handled(Kind.Playlists);
        foreach (var (k, p) in plans)
        {
            var plan = s.For(k);
            foreach (var c in new Control[] { p.repeat, p.day, p.time, p.keep }) c.Enabled = !(storm && k == Kind.Playlists);
            p.repeat.SelectedIndex = -1;
            p.repeat.SelectedIndex = (int)plan.Repeat;
            p.day.SelectedIndex = (int)plan.Day;
            p.time.Value = Math.Clamp(plan.Minutes, 0, 1439);
            p.keep.Value = Math.Clamp(s.Keep(k), 1, 999);
        }
        stormNote.Text = storm ? "StormAmp Server is installed, so playlists are left to it. If it's ever taken off this PC, the plan above takes over." : "";
        stormNote.Visible = storm;
        listFolder.Text = s.PlaylistFolder; asCsv.Checked = s.PlaylistCsv; asM3u.Checked = s.PlaylistM3u;
        (picks, picksNew) = (new(s.PlaylistPicks), s.PlaylistNew);
        SayChosen();
        foreach (var c in new Control[] { listRow, chosenRow.Controls[0], asCsv, asM3u }) c.Enabled = !storm;
        stopPlex.Checked = s.StopPlex; dated.Checked = s.IncludeDated; cache.Checked = s.IncludeCache; logs.Checked = s.IncludeLogs; notify.Checked = s.NotifySuccess;
        cleanAccess.Checked = s.CleanAccess;        // (off until it's ticked: these aren't this app's to delete)
        bool keeps = KeepAlive.StormAmpKeepsIt;
        keepPlex.Checked = s.KeepPlex; keepPlex.Enabled = !keeps;
        keepPlexNote.Text = keeps ? "StormAmp is doing this already, signed in or not. If it ever stops, this one can be turned on."
            : "Starts Plex Media Server again within about a minute if it closes or crashes, while you're signed in. It leaves Plex's own updates alone. If you quit Plex yourself it comes back, so untick this first.";
        SayUpdates();
        startup.Checked = Program.StartsWithWindows || !s.Ready && !Program.Installed;      // (Setup has asked already)
    }

    void SaveSettings()
    {
        string f = folder.Text.Trim().Trim('"');
        Cursor = Cursors.WaitCursor;
        string why = BackupJob.WhyNotFolder(f);
        Cursor = Cursors.Default;
        if (why != null) { Msg.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        string lf = listFolder.Text.Trim().Trim('"');
        if (Files.Same(lf, f)) lf = "";
        if (!Runner.Handled(Kind.Playlists))
        {
            if (lf != "" && BackupJob.WhyNotFolder(lf) is string not) { Msg.Show(this, "The playlist folder: " + not, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!asCsv.Checked && !asM3u.Checked && plans[Kind.Playlists].repeat.SelectedIndex != 0) { Msg.Show(this, "Tick CSV files, M3U8 files or both. To have no playlist backups, set How often to Never.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        }
        Schedule Plan(Kind k) => new() { Repeat = (Repeat)plans[k].repeat.SelectedIndex, Day = (DayOfWeek)plans[k].day.SelectedIndex, Minutes = (int)plans[k].time.Value };
        var now = runner.Settings;
        var next = new Settings
        {
            Folder = f, Full = Plan(Kind.Full), Database = Plan(Kind.Database), Playlists = Plan(Kind.Playlists),
            KeepFull = (int)plans[Kind.Full].keep.Value, KeepDatabase = (int)plans[Kind.Database].keep.Value, KeepPlaylists = (int)plans[Kind.Playlists].keep.Value,
            StopPlex = stopPlex.Checked, IncludeDated = dated.Checked, IncludeCache = cache.Checked, IncludeLogs = logs.Checked, NotifySuccess = notify.Checked, CleanAccess = cleanAccess.Checked,
            PlaylistFolder = lf, PlaylistCsv = asCsv.Checked, PlaylistM3u = asM3u.Checked, PlaylistPicks = new(picks), PlaylistNew = picksNew, KeepPlex = keepPlex.Checked, Stereo = now.Stereo
        };
        // Newly covered external backups are named before anything can happen to them. (The next good backup takes a place.)
        if (next.CleanAccess && (!now.CleanAccess || now.Folder != f || next.KeepFull < now.KeepFull || next.KeepDatabase < now.KeepDatabase))
        {
            var going = new[] { Kind.Full, Kind.Database }.Where(k => next.For(k).Repeat != Repeat.Off).SelectMany(k => Backups.Extra(f, k, next.Keep(k) - 1, true)).Where(b => !b.Ours).ToList();
            if (going.Count > 0 && Msg.Show(this, $"After the next good backup, {(going.Count == 1 ? "this one made by external method" : $"these {going.Count} made by external method")} will be deleted for good:\n\n{Names(going)}\n\nIs that right?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        }
        runner.SaveSettings(next);
        Program.StartsWithWindows = startup.Checked;
        Log.Write("Settings saved");
        tabs.SelectedIndex = 0;
    }

    // ------------------------------------------------------------ Activity
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, BackColor = SystemColors.Window, Font = new Font("Consolas", 9f) };

    TabPage ActivityPage()
    {
        var page = Page("Activity");
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        row.Controls.Add(Btn("Open Log File", () => { if (File.Exists(Log.File_)) Process.Start(new ProcessStartInfo(Log.File_) { UseShellExecute = true })?.Dispose(); }));
        row.Controls.Add(Btn("Quit StormKeeper", quit));
        page.Controls.Add(log);
        page.Controls.Add(row);
        return page;
    }
}

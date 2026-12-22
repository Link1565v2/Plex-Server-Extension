namespace PlexBackupApp;

/// <summary>Which playlists to restore.</summary>
class PickPlaylists : Form
{
    readonly CheckedListBox box = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    readonly List<SavedPlaylist> lists;
    public List<SavedPlaylist> Picked => box.CheckedIndices.Cast<int>().Select(i => lists[i]).ToList();

    public PickPlaylists(List<SavedPlaylist> lists, string extra, Font font)
    {
        this.lists = lists;
        Text = "Restore Playlists"; Font = font; AutoScaleMode = AutoScaleMode.Font; ClientSize = new Size(560, 480); MinimumSize = new Size(420, 340);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; Padding = new Padding(14);
        foreach (var l in lists) box.Items.Add($"{l.Title}   ({l.Items:N0} item{(l.Items == 1 ? "" : "s")}{(l.Smart ? ", smart: comes back as an ordinary playlist" : "")})");
        var note = new Label { Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(520, 0), Padding = new Padding(0, 0, 0, 10),
            Text = "Tick the ones to restore. Each is made as a new playlist, and nothing already in Plex is changed: if the name is taken, the new one gets a number." + extra };
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        var go = new Button { Text = "Restore", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false, DialogResult = DialogResult.OK };
        var all = new Button { Text = "Tick All", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        var no = new Button { Text = "Cancel", AutoSize = true, Padding = new Padding(8, 3, 8, 3), DialogResult = DialogResult.Cancel };
        all.Click += (_, _) => { for (int i = 0; i < box.Items.Count; i++) box.SetItemChecked(i, true); };
        box.ItemCheck += (_, e) => go.Enabled = box.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1) > 0;
        row.Controls.AddRange(new Control[] { go, all, no });
        Controls.Add(box); Controls.Add(note); Controls.Add(row);
        CancelButton = no;
        Theme.On(this);
    }
}

/// <summary>Which playlists are backed up.</summary>
class ChoosePlaylists : Form
{
    readonly CheckedListBox box = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    readonly CheckBox later = new() { Text = "Back up new playlists too, as they're made", AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(0, 10, 0, 0) };
    readonly List<(string id, string title, int items)> lists;

    public bool New => later.Checked;
    /// <summary>Empty when it's simply all of them. One chosen before that isn't in Plex just now is kept as it was.</summary>
    public Dictionary<string, bool> Picks(Dictionary<string, bool> before)
    {
        if (New && box.CheckedItems.Count == lists.Count) return new();
        var all = new Dictionary<string, bool>(before);
        for (int i = 0; i < lists.Count; i++) all[lists[i].id] = box.GetItemChecked(i);
        return all;
    }

    public ChoosePlaylists(List<(string id, string title, int items)> lists, Func<string, bool> wanted, bool andNew, Font font)
    {
        this.lists = lists;
        Text = "Choose Playlists"; Font = font; AutoScaleMode = AutoScaleMode.Font; ClientSize = new Size(560, 520); MinimumSize = new Size(420, 340);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; Padding = new Padding(14);
        foreach (var l in lists) box.Items.Add($"{l.title}   ({l.items:N0} item{(l.items == 1 ? "" : "s")})", wanted(l.id));
        later.Checked = andNew;
        var note = new Label { Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(520, 0), Padding = new Padding(0, 0, 0, 10), Text = "Tick the playlists to back up. Press Save in Settings afterwards." };
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        Button B(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        var ok = B("OK"); var all = B("Tick All"); var none = B("Untick All"); var no = B("Cancel");
        ok.DialogResult = DialogResult.OK; no.DialogResult = DialogResult.Cancel;
        void Set(bool on) { for (int i = 0; i < box.Items.Count; i++) box.SetItemChecked(i, on); }
        all.Click += (_, _) => Set(true);
        none.Click += (_, _) => Set(false);
        void Can(int ticked) => ok.Enabled = ticked > 0 || later.Checked;       // (or there'd be nothing to back up)
        box.ItemCheck += (_, e) => Can(box.CheckedItems.Count + (e.NewValue == e.CurrentValue ? 0 : e.NewValue == CheckState.Checked ? 1 : -1));
        later.CheckedChanged += (_, _) => Can(box.CheckedItems.Count);
        Can(box.CheckedItems.Count);
        row.Controls.AddRange(new Control[] { ok, all, none, no });
        Controls.Add(box); Controls.Add(note); Controls.Add(later); Controls.Add(row);
        CancelButton = no;
        Theme.On(this);
    }
}

/// <summary>Those that were found, but not surely: the person says. Anything not chosen is left out.</summary>
class ReviewMatches : Form
{
    const string LeaveOut = "Leave out";

    public ReviewMatches(FoundAll found, Font font)
    {
        Text = "Are These Right?"; Font = font; AutoScaleMode = AutoScaleMode.Font; ClientSize = new Size(980, 560); MinimumSize = new Size(640, 380);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; ShowInTaskbar = false; Padding = new Padding(14);
        var ask = found.Lists.SelectMany(l => l.Entries.Where(e => e.Status == "review").Select(e => (l, e))).ToList();
        int none = found.Lists.Sum(l => l.Entries.Count(e => e.Status == "none")), sure = found.Lists.Sum(l => l.Entries.Count(e => e.Choice != null));
        var grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, BackgroundColor = SystemColors.Window,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter, SelectionMode = DataGridViewSelectionMode.CellSelect };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Playlist", ReadOnly = true, FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "In the File", ReadOnly = true, FillWeight = 36 });
        grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "In Plex", FillWeight = 46, FlatStyle = FlatStyle.Flat });
        var options = new List<(string label, string key)[]>();
        foreach (var (l, e) in ask)
        {
            // (two that read the same still have to be told apart)
            var opts = new List<(string, string)> { (LeaveOut, null) };
            foreach (var k in e.Candidates)
            {
                string label = found.Names.GetValueOrDefault(k, "Item " + k);
                if (opts.Any(o => o.Item1 == label)) label += $"  [{k}]";
                opts.Add((label, k));
            }
            options.Add(opts.ToArray());
            var r = grid.Rows[grid.Rows.Add(l.List.Title, e.Display)];
            r.Cells[1].ToolTipText = e.Path;
            var c = (DataGridViewComboBoxCell)r.Cells[2];
            c.Items.AddRange(opts.Select(o => (object)o.Item1).ToArray());
            c.Value = LeaveOut;
        }
        grid.DataError += (_, e) => e.ThrowException = false;
        var note = new Label { Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(930, 0), Padding = new Padding(0, 0, 0, 10),
            Text = $"{sure:N0} found for sure. {(ask.Count == 1 ? "This one is" : $"These {ask.Count:N0} are")} only a likely match, so pick the right one, or leave it out." + (none > 0 ? $" {none:N0} more couldn't be found at all, and {(none == 1 ? "is" : "are")} listed at the end." : "") };
        Button B(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        var go = B("Restore"); var accept = B("Accept All Suggestions"); var no = B("Cancel");
        no.DialogResult = DialogResult.Cancel;
        accept.Click += (_, _) => { grid.EndEdit(); for (int i = 0; i < ask.Count; i++) if (options[i].Length > 1) grid.Rows[i].Cells[2].Value = options[i][1].label; };
        go.Click += (_, _) =>
        {
            grid.EndEdit();
            for (int i = 0; i < ask.Count; i++) { string v = (string)grid.Rows[i].Cells[2].Value; ask[i].e.Choice = options[i].First(o => o.label == v).key; }
            DialogResult = DialogResult.OK;
        };
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        row.Controls.AddRange(new Control[] { go, accept, no });
        Controls.Add(grid); Controls.Add(note); Controls.Add(row);
        CancelButton = no;
        Theme.On(this);
    }
}

namespace PlexBackupApp;

/// <summary>Settings, Updates…: what's installed and what's out, how updates are done, and Developer Mode. As StormAmp's
/// Server Updates. Everything here counts at once.</summary>
class UpdatesDialog : Form
{
    static readonly (UpdateMode mode, string name, string about)[] Modes = {
        (UpdateMode.Off, "Off", "Never looks for new versions."),
        (UpdateMode.Tell, "Tell Me", "Looks once a day, and says when there's a new version."),
        (UpdateMode.Ask, "Download and Ask", "Downloads and checks a new version, then waits for you to install it."),
        (UpdateMode.Auto, "Automatic", "Installs a new version by itself once nothing has run for 15 minutes and nothing's due in the next 30, with this window closed.") };

    readonly Updates updates;
    readonly Func<string> busy;
    readonly TableLayoutPanel all = new() { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
    readonly Label head, state, notesHead, wrong, last, modeNote, betaNote, developerNote, skipped, back;
    readonly TextBox notes = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Height = 120, Margin = new Padding(0, 2, 0, 6), TabStop = false };
    readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 }, channel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
    readonly Button look, main, skip, unskip, rollBack, developer;
    readonly FlowLayoutPanel actions = Row(), modeRow = Row(), channelRow = Row(), skipRow = Row(), backRow = Row();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    DateTime developerAsked, backAsked;
    bool filling;

    static FlowLayoutPanel Row() => new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
    static bool Sure(DateTime asked) => DateTime.Now - asked < TimeSpan.FromSeconds(5);
    public static string Short(UpdateMode m) => m == UpdateMode.Off ? "Updates are off." : $"Updates: {Modes.First(x => x.mode == m).name}.";

    Label Words(bool quiet = false, bool bold = false, float size = 9.5f)
        => new() { AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false, Margin = new Padding(0, 4, 0, 4), Tag = quiet ? "quiet" : null, Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size) };
    static Button Btn(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 4, 8, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    public UpdatesDialog(Updates updates, Func<string> busy, Font font)
    {
        this.updates = updates;
        this.busy = busy;
        Text = "Updates"; Font = font; AutoScaleMode = AutoScaleMode.Font; FormBorderStyle = FormBorderStyle.FixedDialog; ClientSize = new Size(600, 400);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; Padding = new Padding(16);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; all.AutoSize = true; all.Dock = DockStyle.None; all.Location = new Point(16, 16);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 570));

        head = Words(bold: true, size: 11f); state = Words(); wrong = Words(); last = Words(true); notesHead = Words(bold: true);
        modeNote = Words(true); betaNote = Words(true); developerNote = Words(true); skipped = Words(true); back = Words(true);
        notesHead.Text = "What's New";
        look = Btn("Check for Updates", () => Task.Run(() => updates.LookAndFetch(say: false)));
        main = Btn("Install Now", Main);
        skip = Btn("Skip This Version", () => { if (updates.State.Available is Release a) updates.Skip(a.Version); });
        unskip = Btn("Stop Skipping It", () => { updates.Skip(""); Task.Run(() => updates.LookAndFetch(say: false)); });
        rollBack = Btn("Roll Back…", RollBack);
        developer = Btn("Turn On…", Developer);

        actions.Controls.AddRange(new Control[] { main, skip, look });
        foreach (var m in Modes) mode.Items.Add(m.name);
        channel.Items.AddRange(new object[] { "Stable", "Beta" });
        void Named(FlowLayoutPanel row, string name, Control c)
        {
            row.Controls.Add(new Label { Text = name, AutoSize = false, Width = 130, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 4, 0, 0) });
            c.Margin = new Padding(0, 4, 0, 0);
            row.Controls.Add(c);
        }
        Named(modeRow, "Updates", mode); Named(channelRow, "Which versions", channel);
        mode.SelectedIndexChanged += (_, _) => Chosen();
        channel.SelectedIndexChanged += (_, _) => Chosen();
        skipRow.Controls.AddRange(new Control[] { unskip, skipped }); backRow.Controls.AddRange(new Control[] { rollBack, back });
        foreach (var l in new[] { skipped, back }) { l.Margin = new Padding(0, 11, 0, 4); l.MaximumSize = new Size(400, 0); }

        var developerHead = Words(bold: true); developerHead.Text = "Developer Mode"; developerHead.Margin = new Padding(0, 12, 0, 0);
        var close = Btn("Close", Close); close.Anchor = AnchorStyles.Right; close.Margin = new Padding(0, 10, 0, 0);
        foreach (var c in new Control[] { head, state, notesHead, notes, wrong, actions, last, modeRow, modeNote, channelRow, betaNote, skipRow, backRow, developerHead, developerNote, developer, close }) all.Controls.Add(c);
        Controls.Add(all);
        CancelButton = close;
        Theme.On(this);
        Fill();
        updates.Changed += Again;
        timer.Tick += (_, _) => Fill();
        timer.Start();
        Disposed += (_, _) => { timer.Dispose(); updates.Changed -= Again; };
    }

    void Again() { try { if (IsHandleCreated) BeginInvoke(Fill); } catch (InvalidOperationException) { } }

    static void Say(Control c, string text) { if (c.Text != text) c.Text = text; }

    void Fill()
    {
        if (IsDisposed || filling) return;
        filling = true;
        all.SuspendLayout();
        try
        {
            var s = updates.State;
            var a = s.Available;
            string cant = updates.WhyNot, running = busy();
            bool asked = updates.Wanted != Updates.Want.Nothing;
            Say(head, a == null || cant != null ? $"Plex Server Extension {updates.MineText} is installed" : $"Plex Server Extension {a.Version}{(a.Beta ? " (beta)" : "")} is out");
            string installed = a == null ? "" : $"You have {updates.MineText}. ";
            Say(state, cant != null && !s.Developer ? cant
                : s.Developer ? "Developer Mode is on, so releases aren't looked for."
                : asked && running != null ? $"{(updates.Wanted == Updates.Want.RollBack ? "Rolling back" : "It's installed")} as soon as this has finished: {running}."
                : updates.Fetching && a != null ? $"{installed}Downloading… {Math.Min(100, updates.Got * 100 / a.Size)}% of {PlexBackupApp.Text.Size(a.Size)}"
                : updates.Looking ? "Checking for a new version…"
                : a == null ? s.LastLook == default ? "Not checked yet." : $"Up to date. Last checked: {PlexBackupApp.Text.When(s.LastLook)}."
                : a.Ready ? $"{installed}Downloaded and checked, ready to install. The app closes for about a minute, then goes on in the tray."
                : $"{installed}Not downloaded yet ({PlexBackupApp.Text.Size(a.Size)}).");
            Say(notes, (a?.Notes ?? "").ReplaceLineEndings());
            notes.Visible = notesHead.Visible = cant == null && a?.Notes.Length > 0;
            Say(wrong, updates.Error);
            wrong.ForeColor = Theme.Bad;
            wrong.Visible = cant == null && updates.Error != "";
            Say(last, s.Last == null ? "" : $"Last update ({PlexBackupApp.Text.When(s.Last.At)}): {s.Last.Message}");
            last.Visible = s.Last != null;
            last.ForeColor = s.Last is { Ok: false } ? Theme.Bad : Theme.Quiet;

            actions.Visible = cant == null;
            look.Enabled = !updates.Looking && !updates.Fetching;
            skip.Visible = a != null;
            main.Visible = a != null || asked;
            Say(main, asked ? "Not Yet" : a is { Ready: true } ? "Install Now" : "Download");
            main.Enabled = asked || !updates.Fetching && !updates.Looking;

            foreach (var c in new Control[] { modeRow, modeNote, channelRow, betaNote }) c.Visible = cant == null;
            if (!mode.DroppedDown) mode.SelectedIndex = (int)s.Mode;
            if (!channel.DroppedDown) channel.SelectedIndex = s.Beta ? 1 : 0;
            Say(modeNote, Modes[(int)s.Mode].about);
            string own = null;
            try { own = Updates.Feed().own; } catch (UpdateException) { }
            Say(betaNote, (s.Beta ? "Betas too: new things sooner, less tried." : "Stable releases only.") + (own == null ? "" : $" Looked for at {own}, not this project's own releases."));
            skipRow.Visible = cant == null && s.Skip != "";
            Say(skipped, $"{s.Skip} is being skipped.");
            string previous = cant == null ? updates.Previous : null;
            backRow.Visible = previous != null;
            Say(back, $"Puts {previous} back, the version before this one.");
            Say(rollBack, Sure(backAsked) ? "Tap Again to Roll Back" : "Roll Back…");

            Say(developerNote, s.Developer
                ? "On. Releases aren't looked for, downloaded or installed, because an update would replace your own build. Turn it off to update from releases again: the next one newer than your build replaces it."
                : "For people changing this app's own code, or running a fork of it. Releases stop, as an update would replace your own build. Keeping up with new versions is then yours to do.");
            Say(developer, Sure(developerAsked) ? $"Tap Again to Turn {(s.Developer ? "Off" : "On")}" : s.Developer ? "Turn Off…" : "Turn On…");
        }
        finally { all.ResumeLayout(); filling = false; }
    }

    void Chosen()
    {
        if (filling || mode.SelectedIndex < 0 || channel.SelectedIndex < 0) return;
        bool beta = channel.SelectedIndex == 1, other = beta != updates.State.Beta;
        var m = (UpdateMode)mode.SelectedIndex;
        updates.Choose(m, beta);
        if (m != UpdateMode.Off && (other || updates.State.Available is { Ready: false })) Task.Run(() => updates.LookAndFetch(say: false));
    }

    void Main()
    {
        var a = updates.State.Available;
        if (updates.Wanted != Updates.Want.Nothing) { updates.Ask(Updates.Want.Nothing); return; }
        if (a is not { Ready: true }) { Task.Run(updates.Fetch); return; }
        updates.Ask(Updates.Want.Install);
        if (busy() == null) Close();        // (else it says what it's waiting for, and can be called off)
    }

    void RollBack()
    {
        if (!Sure(backAsked)) { backAsked = DateTime.Now; Fill(); return; }
        backAsked = default;
        updates.Ask(Updates.Want.RollBack);
        if (busy() == null) Close();
    }

    void Developer()
    {
        if (!Sure(developerAsked)) { developerAsked = DateTime.Now; Fill(); return; }
        developerAsked = default;
        updates.SetDeveloper(!updates.State.Developer);
        Fill();
    }
}

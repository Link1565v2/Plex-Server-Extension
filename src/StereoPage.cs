namespace PlexBackupApp;

/// <summary>The Stereo Sound page of the window.</summary>
partial class MainForm
{
    static readonly (string name, double level)[] Levels = { ("Strong: voices well out in front", 0.30), ("Medium: a fuller sound", 0.50), ("Light: closest to the surround mix", 0.707) };
    readonly CheckBox stNight = Chk("Do this every night, between"), stFirst = Chk("Make the new track the one that plays first"), stFirstLang = Chk(""), stReorder = Chk("Even in files that need nothing else"), stConvert = Chk("Do AVI, WMV and other old types too, by turning them into MKVs");
    readonly TimeBox stFrom = new() { Width = 100 }, stTo = new() { Width = 100 };
    readonly ComboBox stLevel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290 };
    readonly ComboBox stLang = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, MaxDropDownItems = 16 };
    readonly Label stLangSystem = Note(""), stLangKinds = Note(""), stLangHow = Note(""), stLangSubs = Note(""), stEarlier = Note("");
    FlowLayoutPanel stEarlierRow;
    readonly NumericUpDown stKeep = new() { Minimum = 0, Maximum = 90, Width = 70 }, stAtOnce = new() { Minimum = 1, Maximum = 8, Width = 70 };
    readonly TextBox stTools = new() { Width = 440, Margin = new Padding(0, 6, 8, 4) };
    readonly FlowLayoutPanel stLibs = new() { AutoSize = true, MaximumSize = new Size(700, 0), Margin = Padding.Empty };
    readonly Label stState = Lbl("");
    Button stGo, stOne, stCheck;
    List<string> stSkipped = new();

    static Label Note(string t) => new() { Text = t, AutoSize = true, Tag = "quiet", MaximumSize = new Size(700, 0), Margin = new Padding(0, 2, 0, 6), Font = new Font("Segoe UI", 9.5f) };
    static FlowLayoutPanel Row(params Control[] c) { var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty }; r.Controls.AddRange(c); return r; }

    TabPage StereoPage()
    {
        var page = Page("Stereo Sound");
        var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        Label In(string t) { var l = Lbl(t); l.Margin = new Padding(0, 7, 8, 4); return l; }
        f.Controls.Add(Lbl("Clear Voices in Stereo", true, 11f));
        f.Controls.Add(Note("Films and episodes in surround can be hard to hear on a TV or phone, because the voices get lost when the sound is mixed down. This adds a stereo track with the voices brought forward and an even loudness. The picture, the surround sound and the subtitles are copied as they are. Before the original is replaced, the picture and sound are checked to be the same, and the subtitles and chapters to be all there."));
        stState.MaximumSize = new Size(700, 0);
        f.Controls.Add(stState);
        stCheck = Btn("Check Library", () => AskStereo("Checking the library", ct => { using var plex = new PlexApi(); return Stereo.Find(runner.Settings.Stereo, plex, runner.Progress, ct); }));
        stOne = Btn("Try One…", TryOne);
        stGo = Btn("Start Now", StartStereo);
        f.Controls.Add(Row(stCheck, stOne, stGo, Btn("What's Been Done…", ShowDone)));

        f.Controls.Add(Lbl("When", true, 11f));
        stNight.Margin = new Padding(0, 6, 8, 0);
        f.Controls.Add(Row(stNight, stFrom, In(" and "), stTo));
        f.Controls.Add(Row(In("Files at once:"), stAtOnce));
        f.Controls.Add(Note("More is quicker, but keeps the PC and its drives busier; it all runs at low priority. A file that's begun is finished, backups go first, and anything being watched is left for another night. New ones are found by themselves."));

        f.Controls.Add(Lbl("Libraries", true, 11f));
        f.Controls.Add(stLibs);

        f.Controls.Add(Lbl("Sound", true, 11f));
        stLevel.Items.AddRange(Levels.Select(l => (object)l.name).ToArray());
        f.Controls.Add(Row(In("Voices:"), stLevel));
        stLang.Items.AddRange(Languages.Choices.Select(l => (object)l.name).ToArray());
        stLang.SelectedIndexChanged += (_, _) => SayLanguage();
        f.Controls.Add(Row(In("Language:"), stLang));
        f.Controls.Add(stLangSystem);
        f.Controls.Add(stLangKinds);
        stEarlier.MaximumSize = new Size(520, 0);
        stEarlier.Margin = new Padding(0, 9, 10, 4);
        f.Controls.Add(stEarlierRow = Row(stEarlier, Btn("Do Those Too…", RedoEarlier)));
        f.Controls.Add(stFirstLang);
        f.Controls.Add(stReorder);
        stReorder.Margin = new Padding(stFirstLang.Margin.Left + 24, stFirstLang.Margin.Top, stFirstLang.Margin.Right, stFirstLang.Margin.Bottom);
        stFirstLang.CheckedChanged += (_, _) => stReorder.Enabled = stFirstLang.Checked;
        f.Controls.Add(stLangHow);
        f.Controls.Add(stLangSubs);
        f.Controls.Add(stFirst);
        f.Controls.Add(Note("With this on, a surround system starts with the stereo track too, until the other one is picked in Plex. With it off, stereo devices need the new track picked."));

        f.Controls.Add(Lbl("Originals", true, 11f));
        f.Controls.Add(Row(In("Keep each original for"), stKeep, In(" days, then delete it (0: don't keep them)")));
        f.Controls.Add(Note($"They're kept in \"{Stereo.KeptFolder}\" on the same drive, and take as much room again until they go. No more are done while a drive is under a twentieth free."));

        f.Controls.Add(Lbl("Old File Types", true, 11f));
        f.Controls.Add(stConvert);
        f.Controls.Add(Note("MKV, MP4 and M4V files keep their type and name. The old types can't hold the new track, and a file with a new name can look like a different one to Plex: posters, titles and other details you've changed by hand could be lost. So they're left alone unless you tick this."));

        f.Controls.Add(Lbl("ffmpeg", true, 11f));
        f.Controls.Add(Row(stTools, Btn("Browse…", () => { using var d = new FolderBrowserDialog { Description = "The folder with ffmpeg.exe and ffprobe.exe", UseDescriptionForTitle = true }; if (d.ShowDialog(this) == DialogResult.OK) stTools.Text = d.SelectedPath; })));
        f.Controls.Add(Note("The free program that does the work. Leave this empty to use the one that comes with StormKeeper, or choose the folder of another copy."));

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(Btn("Save", () => SaveStereo()));
        buttons.Controls.Add(Btn("Undo Changes", LoadStereo));
        page.Controls.Add(f);
        page.Controls.Add(buttons);
        return page;
    }

    string ChosenLanguage => Languages.Choices[Math.Max(0, stLang.SelectedIndex)].code;

    /// <summary>What's said about the language, in its name.</summary>
    void SayLanguage()
    {
        string code = ChosenLanguage, l = Languages.Name(code), plain = Languages.Plain(code);
        stFirstLang.Text = $"Always play {l} first, in files that have it";
        stLangHow.Text = $"{l} goes first and gets a clear stereo track if it's only there in surround. Other languages all stay. The second tick is only for accounts or players that don't pick {plain} by themselves: it copies a lot of files just to change their order.";
        stLangSubs.Text = $"Subtitles are marked to match: with {plain} sound, only those for signs and foreign parts come on; with no {plain} sound, the full {plain} ones.";
        stLangKinds.Visible = Languages.HasKinds(code);
        stLangKinds.Text = Languages.AboutKinds(code);
    }

    /// <summary>Films left with an earlier language get the one chosen now.</summary>
    void RedoEarlier()
    {
        if (!SaveStereo()) return;
        var s = runner.Settings.Stereo;
        if (s.Earlier.Count > 0 && Msg.Ask(this, $"Look at the films that were already here again, for {Languages.Name(s.Language)}?\n\n{Languages.WhatRedoing(s.Language)}", "Stereo Sound", 1, "Do Those Too", "Cancel") == 0)
        {
            s = s.In(s.Language, true);
            s.Change(s.Language, true, DateTime.Now);
            runner.SaveStereo(s);
        }
        LoadStereo();
    }

    void LoadStereo()
    {
        var s = runner.Settings.Stereo;
        stNight.Checked = s.On;
        stFrom.Value = s.From; stTo.Value = s.To;
        stLevel.SelectedIndex = Enumerable.Range(0, Levels.Length).MinBy(i => Math.Abs(Levels[i].level - s.Level));
        stFirst.Checked = s.First;
        stConvert.Checked = s.Convert;
        stLang.SelectedIndex = Array.FindIndex(Languages.Choices, l => l.code == Languages.Right(s.Language));
        SayLanguage();
        stLangSystem.Text = Languages.AboutSystem();
        stEarlierRow.Visible = s.Earlier.Count > 0;
        stEarlier.Text = Languages.AboutEarlier(s);
        stFirstLang.Checked = s.English;
        stReorder.Checked = s.Reorder;
        stReorder.Enabled = s.English;
        stAtOnce.Value = Math.Clamp(s.AtOnce, 1, 8);
        stKeep.Value = Math.Clamp(s.KeepDays, 0, 90);
        stTools.Text = s.FFmpeg;
        stTools.PlaceholderText = Stereo.FindTools("") ?? "Not found: run StormKeeper's setup again, or choose its folder";
        stSkipped = new(s.Skip);
        foreach (CheckBox c in stLibs.Controls.OfType<CheckBox>()) c.Checked = !stSkipped.Contains((string)c.Tag);
    }

    /// <summary>The libraries are asked of Plex, away from the window's own thread.</summary>
    async void FillLibraries()
    {
        if (stLibs.Controls.OfType<CheckBox>().Any()) return;
        List<(string key, string title)> libs = null;
        string wrong = null;
        try { libs = await Task.Run(() => Stereo.Libraries(CancellationToken.None)); } catch (Exception e) { wrong = e.Message; }
        if (IsDisposed || stLibs.Controls.OfType<CheckBox>().Any()) return;
        stLibs.Controls.Clear();
        if (libs == null) stLibs.Controls.Add(Note(wrong));
        else foreach (var (key, title) in libs) { var c = Chk(title); c.Tag = key; c.Margin = new Padding(0, 2, 18, 2); c.Checked = !stSkipped.Contains(key); stLibs.Controls.Add(c); }
        Theme.Dress(stLibs);
    }

    bool SaveStereo()
    {
        string tools = stTools.Text.Trim().Trim('"');
        if (Stereo.FindTools(tools) == null && (tools != "" || stNight.Checked)) { Msg.Show(this, tools == "" ? "ffmpeg isn't found. It comes with StormKeeper: run its setup again, or choose the folder of another copy." : "ffmpeg.exe and ffprobe.exe aren't both in that folder.", "Stereo Sound", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
        var shown = stLibs.Controls.OfType<CheckBox>().ToList();
        // (libraries that couldn't be shown now keep what was chosen for them)
        var skip = stSkipped.Where(k => shown.All(c => (string)c.Tag != k)).Concat(shown.Where(c => !c.Checked).Select(c => (string)c.Tag)).ToList();
        var was = runner.Settings.Stereo;
        if (stNight.Checked && !was.On && Msg.Show(this, $"Every night, films and episodes in the ticked libraries that need it will be replaced by a copy with the new stereo track{(stFirstLang.Checked ? $", or with {Languages.Name(ChosenLanguage)} first" : "")}.\n\n{(stKeep.Value == 0 ? "The originals won't be kept." : $"Each original is kept for {stKeep.Value} day{(stKeep.Value == 1 ? "" : "s")}, then deleted for good.")}\n\nIf you haven't yet, use Try One… first, and listen to it in Plex. Turn this on?", "Stereo Sound", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
        string language = ChosenLanguage, before = Languages.Right(was.Language);
        int which = language == before || !Stereo.Begun ? -1 : Msg.Ask(this, $"Films that come from now on will go by {Languages.Name(language)} instead of {Languages.Name(before)}. What about those already here?\n\nOnly New Ones: those already here stay with {Languages.Name(before)}, also the ones still to do.\n\nThose Here Too: {Languages.WhatRedoing(language)}", "Stereo Sound", 0, "Only New Ones", "Those Here Too", "Cancel");
        if (which == 2) return false;
        var now = new StereoSettings { Language = before, Earlier = was.Earlier, Redo = was.Redo, On = stNight.Checked, From = (int)stFrom.Value, To = (int)stTo.Value, Level = Levels[Math.Max(0, stLevel.SelectedIndex)].level, Kbps = was.Kbps, First = stFirst.Checked, Convert = stConvert.Checked, English = stFirstLang.Checked, Reorder = stReorder.Checked, AtOnce = (int)stAtOnce.Value, KeepDays = (int)stKeep.Value, Skip = skip, FFmpeg = tools };
        if (which >= 0) now.Change(language, which == 1, DateTime.Now);
        else now.Language = language;
        runner.SaveStereo(now);
        stSkipped = new(skip);
        stEarlierRow.Visible = now.Earlier.Count > 0;
        stEarlier.Text = Languages.AboutEarlier(now);
        Log.Write("Stereo Sound settings saved");
        return true;
    }

    void FillStereo()
    {
        var (done, failed, left, at) = Stereo.Counts();
        stState.Text = at == null ? "The library hasn't been checked yet." : $"{left:N0} to do (checked {Text_(at)[..1].ToLower() + Text_(at)[1..]}), {done:N0} done{(failed > 0 ? $", {failed:N0} left as they were" : "")}.";
        stGo.Enabled = stOne.Enabled = stCheck.Enabled = runner.Busy == null;
    }

    void AskStereo(string what, Func<CancellationToken, List<StereoItem>> work)
    {
        if (!SaveStereo()) return;
        runner.Ask(what, work, (found, wrong) => AfterJob(() =>
        {
            if (wrong != null) Msg.Show(this, wrong, "Stereo Sound", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (found != null) Msg.Show(this, found.Count == 0 ? "There's nothing to do: everything that needed it has been dealt with."
                : $"{found.Count(x => x.New):N0} to have a new stereo track.\n{found.Count(x => !x.New):N0} only to have {(found.Select(x => x.Language).Distinct().Count() > 1 ? "their language" : Languages.Name(found[0].Language))} put first (these are quick).", "Stereo Sound", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }));
    }

    void StartStereo()
    {
        if (!SaveStereo()) return;
        int keep = runner.Settings.Stereo.KeepDays;
        if (Msg.Show(this, $"Start on everything in the ticked libraries that needs a stereo track{(stFirstLang.Checked ? $", or {Languages.Name(ChosenLanguage)} put first" : "")}?\n\nIt goes on until it's finished or you press Cancel, and carries on where it left off next time. {(keep == 0 ? "The originals won't be kept." : $"Each original is kept for {keep} day{(keep == 1 ? "" : "s")}, then deleted for good.")}", "Stereo Sound", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes) runner.AddStereo(false);
    }

    void TryOne()
    {
        if (!SaveStereo()) return;
        using var d = new OpenFileDialog { Title = "A Film or Episode in Surround", Filter = "Films and episodes|*.mkv;*.mp4;*.m4v;*.avi;*.divx;*.wmv;*.asf;*.mpg;*.mpeg;*.ts;*.m2ts;*.mov;*.flv;*.webm" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        string file = d.FileName, title = Path.GetFileNameWithoutExtension(file);
        var s = runner.Settings.Stereo;
        int days = Math.Max(7, s.KeepDays);
        runner.Ask("Adding stereo sound", ct =>
        {
            string tools = Stereo.FindTools(s.FFmpeg) ?? throw new BackupException("ffmpeg isn't found. Choose its folder on the Stereo Sound page.");
            PlexApi plex = null;
            try
            {
                // (it works without Plex too, but if it's there it's asked)
                try { plex = new PlexApi(); if (plex.Playing(ct).Contains(file)) throw new LaterException("It's being watched. Try again when that's finished."); }
                catch (LaterException) { throw; }
                catch (BackupException) { plex?.Dispose(); plex = null; }
                runner.Progress.Plain = true;
                runner.Progress.Start(title, 1000);
                if (Stereo.Do(file, title, s, tools, days, (share, doing) => { runner.Progress.Set((long)(share * 1000)); runner.Progress.Stage = title + (doing == null ? "" : $" ({doing})"); }, ct, plex)) return "";
            }
            finally { plex?.Dispose(); runner.Progress.Plain = false; }
            return Stereo.Records().First(r => r.file.Equals(file, StringComparison.OrdinalIgnoreCase)).r.Why;
        }, (why, wrong) => AfterJob(() =>
        {
            if (wrong != null) Msg.Show(this, "The file is as it was.\n\n" + wrong, "Try One", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (why is { Length: > 0 }) Msg.Show(this, $"Nothing was done. {why}.", "Try One", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else if (why == "") Msg.Show(this, $"{title} is done.\n\nPlay it in Plex, on something with stereo sound. (Plex may take a minute to notice it.) The original is kept for {days} days: What's Been Done… can put it back, and then you can try another setting.", "Try One", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }));
    }

    void ShowDone()
    {
        using var d = new Form { Text = "What's Been Done", Font = Font, AutoScaleMode = AutoScaleMode.Font, ClientSize = new Size(860, 520), MinimumSize = new Size(560, 320), MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Padding = new Padding(16), ShowInTaskbar = false };
        var l = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true };
        foreach (var (t, w) in new[] { ("When", 170), ("What", 360), ("How It Went", 280) }) l.Columns.Add(t, w);
        Button back = null;
        void Fill()
        {
            l.BeginUpdate();
            l.Items.Clear();
            // (those that needed nothing are left out: there can be thousands)
            foreach (var (file, r) in Stereo.Records().Where(x => x.r.Result != "skipped").Take(1000))
                l.Items.Add(new ListViewItem(new[] { Text_(r.At), r.Title, r.Result == "done" ? r.Kept != null ? $"{(r.Why == "" ? "Done" : r.Why)}. Original kept until {r.KeepUntil:d MMM}" : r.Why == "" ? "Done" : r.Why : r.Result == "back" ? "The original was put back" : "Left as it was: " + r.Why }) { Tag = (file, r), ToolTipText = file + (r.Why == "" ? "" : "\n" + r.Why) });
            l.EndUpdate();
            back.Enabled = false;
        }
        back = Btn("Put Original Back…", () =>
        {
            var (file, r) = ((string, StereoRecord))l.SelectedItems[0].Tag;
            if (runner.Busy != null) { Msg.Show(d, "Something's running. Try again when it's finished.", "What's Been Done", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (Msg.Show(d, $"Put the original of {r.Title} back, and take away the one with the new track?", "What's Been Done", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            // (a job that's due can start while the question's up)
            if (runner.Busy != null) { Msg.Show(d, "Something started running in the meantime. Try again when it's finished.", "What's Been Done", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try { Stereo.PutBack(file); } catch (Exception e) when (e is BackupException or IOException or UnauthorizedAccessException) { Msg.Show(d, e.Message, "What's Been Done", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Fill();
        });
        l.SelectedIndexChanged += (_, _) => back.Enabled = l.SelectedItems.Count == 1 && (((string, StereoRecord))l.SelectedItems[0].Tag).Item2.Kept != null;
        var close = Btn("Close", () => d.Close());
        var again = Btn("Try Failed Ones Again", () =>
        {
            int n = Stereo.RetryFailed();
            Msg.Show(d, n == 0 ? "There are none that were left as they were after two tries." : $"{n:N0} will be tried again the next time stereo sound runs.", "What's Been Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
        var (keptCount, keptBytes) = Stereo.KeptNow();
        var keptNote = Lbl(keptCount == 0 ? "No originals are being kept." : $"{keptCount:N0} original{(keptCount == 1 ? "" : "s")} kept, {PlexBackupApp.Text.Size(keptBytes)} in all.");
        keptNote.Tag = "quiet"; keptNote.Margin = new Padding(8, 11, 0, 4);
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        row.Controls.AddRange(new Control[] { back, again, close, keptNote });
        d.Controls.Add(l);
        d.Controls.Add(row);
        d.CancelButton = close;
        Fill();
        Theme.On(d);
        d.ShowDialog(this);
        FillStereo();
    }
}

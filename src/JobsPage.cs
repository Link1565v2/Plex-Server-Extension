namespace PlexBackupApp;

/// <summary>The Jobs page: what's running now, and what's waiting or coming up next.</summary>
partial class MainForm
{
    readonly ListView jobs = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true };
    readonly Label jobsNote = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
    List<string[]> jobsShown = new();

    TabPage JobsPage()
    {
        var page = Page("Jobs");
        foreach (var (t, w) in new[] { ("What", 330), ("State", 90), ("How Far", 190), ("When", 150) }) jobs.Columns.Add(t, w);
        // (redrawn twice a second: this keeps it from flickering)
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(jobs, true);
        page.Controls.Add(jobs);
        page.Controls.Add(jobsNote);
        return page;
    }

    static string Clock(DateTime d) => d.Date == DateTime.Today ? $"{d:h:mm tt}" : d.Date == DateTime.Today.AddDays(1) ? $"Tomorrow {d:h:mm tt}" : $"{d:ddd d MMM, h:mm tt}";

    /// <summary>Each row: what, state, how far, when, and the words shown on hovering.</summary>
    List<string[]> JobRows()
    {
        var rows = new List<string[]>();
        var now = DateTime.Now;
        string busy = runner.Busy;
        var live = Stereo.Live();

        // ---- running
        if (busy != null)
        {
            var p = runner.Progress;
            long done = p.Done, total = p.Total;
            string far = live != null ? $"{live.Value.ended:N0} of {live.Value.count:N0}" + (total > 0 ? $" ({done * 100 / total}%)" : "")
                : total <= 0 ? "" : p.Plain ? $"{done * 100 / total}%" : p.Counting ? $"{done:N0} of {total:N0} files" : $"{PlexBackupApp.Text.Size(done)} of {PlexBackupApp.Text.Size(total)}";
            rows.Add(new[] { busy, runner.Cancelling ? "Cancelling" : "Running", far, "Since " + Clock(runner.JobBegan), live != null ? "" : p.Stage });
            if (live != null)
                foreach (var f in live.Value.now)
                    rows.Add(new[] { "    " + f.title, "Working", f.doing ?? $"{f.share:0%}", "Since " + Clock(f.since), f.file });
        }

        // ---- waiting and coming up
        var later = new List<(DateTime when, string[] row)>();
        foreach (Kind k in new[] { Kind.Database, Kind.Full, Kind.Playlists })
        {
            if (busy == PlexBackupApp.Text.Name(k)) continue;
            if (Runner.Handled(k)) continue;
            if (runner.Next(k) is not DateTime d) continue;
            bool due = d <= now;
            later.Add((due ? now : d, new[] { PlexBackupApp.Text.Name(k), due ? "Waiting" : "Scheduled", due ? busy == null ? "Starting soon" : busy == "Adding stereo sound" ? "Once the files now being done finish" : "After this job" : "", due ? "Now" : Clock(d), "" }));
        }
        var s = runner.Settings.Stereo;
        if (busy != "Adding stereo sound" && s.On)
        {
            var (_, _, left, _) = Stereo.Counts();
            var d = runner.StereoNext(now);
            later.Add((d, new[] { "Adding stereo sound", d <= now ? "Waiting" : "Scheduled", left > 0 ? $"{left:N0} to do" : "", d <= now ? "Now" : Clock(d), "" }));
        }
        rows.AddRange(later.OrderBy(x => x.when).Select(x => x.row));

        // ---- the next files, in the order they'll be done
        if (live != null)
        {
            foreach (var t in live.Value.next) rows.Add(new[] { "    " + t.title, "Queued", "", "", t.file });
            int more = live.Value.count - live.Value.taken - live.Value.next.Count;
            if (more > 0) rows.Add(new[] { $"    …and {more:N0} more", "Queued", "", "", "" });
        }
        return rows;
    }

    void FillJobs()
    {
        var rows = JobRows();
        if (rows.Count == jobsShown.Count && rows.Zip(jobsShown).All(x => x.First.SequenceEqual(x.Second))) return;
        jobs.BeginUpdate();
        if (rows.Count == jobs.Items.Count)
            for (int i = 0; i < rows.Count; i++)
            {
                var it = jobs.Items[i];
                for (int c = 0; c < 4; c++) if (it.SubItems[c].Text != rows[i][c]) it.SubItems[c].Text = rows[i][c];
                it.ToolTipText = rows[i][4];
            }
        else
        {
            jobs.Items.Clear();
            jobs.Items.AddRange(rows.Select(r => new ListViewItem(r[..4]) { ToolTipText = r[4] }).ToArray());
        }
        foreach (ListViewItem it in jobs.Items) it.ForeColor = it.SubItems[1].Text is "Running" or "Working" ? jobs.ForeColor : it.SubItems[1].Text is "Queued" or "Scheduled" ? Quiet : jobs.ForeColor;
        jobs.EndUpdate();
        jobsShown = rows;
        jobsNote.Text = runner.Busy == null ? "Nothing's running. Backups and stereo sound start by themselves at their times." : "Backups go before stereo sound: a file that's begun is finished first.";
    }
}

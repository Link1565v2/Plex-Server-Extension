namespace PlexBackupApp;

/// <summary>The page's Stereo Sound tab. Off until it's turned on, with libraries picked and folders it may change.</summary>
public static class StereoWeb
{
    /// <param name="Those">What becomes of films already here when the language changes: "new" (only new ones) or "all".</param>
    public record Sound(bool On, int From, int To, double Level, bool First, bool Convert, int AtOnce, string Language, bool LanguageFirst, bool Reorder, int KeepDays, List<string> Only, List<string> Media, string Tools, string Those);
    record Film(string File);

    /// <summary>The folders whose films may be changed: in a container, those shared with it to be written to; else those chosen on the page.</summary>
    public static List<string> Media(Web.Server server, Settings s) =>
        Os.InContainer ? Mounts.Writable().Where(m => !s.Folders(Kind.Playlists).Append(s.Folder).Append("/backups").Any(b => Files.Same(b, m))).ToList() : server.Media ?? new();

    /// <summary>Why a folder can't be used, or null.</summary>
    public static string WhyNot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return "Give each folder's full path, such as /srv/films.";
        if (Os.Real(folder) is not string real || !Directory.Exists(real)) return $"{folder} isn't there, or StormKeeper isn't allowed to look in it.";
        if (real == "/" || new[] { "/bin", "/boot", "/dev", "/etc", "/lib", "/lib64", "/proc", "/run", "/sbin", "/sys", "/usr" }.Any(s => real == s || real.StartsWith(s + "/"))) return $"{folder} is the system's own. Choose a folder with films in it.";
        foreach (var own in new[] { Plex.DataFolder, Env.Data }.Select(d => Os.Real(d) ?? d))
            if ((real + "/").StartsWith(own.TrimEnd('/') + "/") || (own + "/").StartsWith(real + "/")) return $"{folder} has {(own == (Os.Real(Env.Data) ?? Env.Data) ? "StormKeeper's" : "Plex's")} own data in it, which is never changed. Choose the films' folders inside it.";
        return Os.CanWriteIn(real) ? null : $"StormKeeper isn't allowed to write in {folder}." + (Os.InContainer ? "" : $" To let it, run this on the server: sudo stormkeeper media '{folder.Replace("'", "'\\''")}'");
    }

    /// <summary>Why the folders can't be saved, or null. Only new ones are asked about: one that was fine before may be on a drive
    /// that's away, and is said on the page.</summary>
    public static string Refused(List<string> folders, List<string> had) => folders.Except(had).Select(WhyNot).FirstOrDefault(w => w != null);

    const string NoTools = "FFmpeg, which does the work, isn't on this server.";
    static string ToolsHelp => Os.InContainer ? "It should be in StormKeeper's image: build that again." : "Install it (on Debian and Ubuntu: sudo apt install ffmpeg), then look here again.";

    public static void Map(WebApplication app, Runner runner, Web.Server server, Action save)
    {
        // (nothing's picked until somebody does)
        runner.Settings.Stereo.Only ??= new();
        Os.Media = () => Media(server, runner.Settings);
        List<StereoItem> found = null;
        string said = null; bool well = true;

        app.MapGet("/api/stereo", () =>
        {
            var s = runner.Settings.Stereo;
            var (done, failed, left, at) = Stereo.Counts();
            var (kept, bytes) = Stereo.KeptNow();
            string tools = Stereo.FindTools(s.FFmpeg);
            var items = found;
            return new
            {
                sound = new Sound(s.On, s.From, s.To, s.Level, s.First, s.Convert, s.AtOnce, Languages.Right(s.Language), s.English, s.Reorder, s.KeepDays, s.Only ?? new(), Media(server, runner.Settings), s.FFmpeg, null),
                languages = Languages.Choices.Select(c => new { c.code, c.name, said = Languages.Name(c.code), plain = Languages.Plain(c.code), kinds = Languages.AboutKinds(c.code) }),
                system = Languages.AboutSystem(), earlier = Languages.AboutEarlier(s),
                container = Os.InContainer, media = Media(server, runner.Settings).Select(m => new { path = m, problem = WhyNot(m) }),
                tools, noTools = tools == null ? $"{NoTools} {ToolsHelp}" : null,
                state = at == null ? "The library hasn't been checked yet." : $"{left:N0} to do (checked {Text.When(at)}), {done:N0} done{(failed > 0 ? $", {failed:N0} left as they were" : "")}.",
                next = s.On ? "Next: " + (runner.StereoNext(DateTime.Now) is var n && n <= DateTime.Now ? "soon" : Text.When(n)) : "It isn't on, so nothing's done by itself.",
                barred = Stereo.Barred is { count: > 0 } b ? $"{b.count:N0} left alone because of where they are. {b.first}" : null,
                kept = kept == 0 ? "No originals are being kept." : $"{kept:N0} original{(kept == 1 ? "" : "s")} kept, {Text.Size(bytes)} in all.",
                said, well, found = items?.Take(200).Select(i => new { file = i.File, title = i.Title })
            };
        });
        app.MapGet("/api/stereo/libraries", (CancellationToken ct) => Stereo.Libraries(ct).Select(l => new { id = l.key, l.title }));
        app.MapPost("/api/stereo", (Sound n) =>
        {
            var was = runner.Settings.Stereo;
            if (n.From is < 0 or >= 1440 || n.To is < 0 or >= 1440) throw new BackupException("Those hours aren't right.");
            if (n.Level is not (> 0 and <= 1) || n.AtOnce is < 1 or > 8 || n.KeepDays is < 0 or > 90) throw new BackupException("One of the numbers isn't right.");
            if (Languages.Right(n.Language) != n.Language) throw new BackupException("Choose a language from the list.");
            string tools = (n.Tools ?? "").Trim();
            if (tools != "" && tools != was.FFmpeg && Stereo.FindTools(tools) == null) throw new BackupException("ffmpeg and ffprobe aren't both in that folder.");
            var only = (n.Only ?? new()).Distinct().ToList();
            var media = (n.Media ?? new()).Select(m => m.Trim()).Where(m => m != "").Select(m => m.Length > 1 ? m.TrimEnd('/') : m).Distinct().ToList();
            if (!Os.InContainer && Refused(media, Media(server, runner.Settings)) is string bad) throw new BackupException(bad);
            if (n.On)
            {
                if (Stereo.FindTools(tools) == null) throw new BackupException($"{NoTools} {ToolsHelp}");
                if (only.Count == 0) throw new BackupException("Pick at least one library first.");
                if ((Os.InContainer ? Media(server, runner.Settings) : media).Count == 0) throw new BackupException(Os.InContainer ? "StormKeeper can only read your films. Run its setup again and tick the folders it may change." : "Add the folders with the films it may change first.");
            }
            string before = Languages.Right(was.Language);
            bool changing = n.Language != before;
            if (changing && Stereo.Begun && n.Those is not ("new" or "all"))
                return Results.Json(new { error = $"Films that come from now on will go by {Languages.Name(n.Language)} instead of {Languages.Name(before)}. What about those already here?\n\nOnly New Ones: those already here stay with {Languages.Name(before)}, also the ones still to do.\n\nThose Here Too: {Languages.WhatRedoing(n.Language)}", those = true }, statusCode: 400);
            var s = new StereoSettings
            {
                On = n.On, From = n.From, To = n.To, Level = n.Level, Kbps = was.Kbps, First = n.First, Convert = n.Convert, AtOnce = n.AtOnce, English = n.LanguageFirst, Reorder = n.Reorder, KeepDays = n.KeepDays,
                Skip = was.Skip, Only = only, FFmpeg = tools, Language = before, Earlier = was.Earlier, Redo = was.Redo
            };
            if (changing && Stereo.Begun) s.Change(n.Language, n.Those == "all", DateTime.Now); else s.Language = n.Language;
            if (!Os.InContainer) { server.Media = media; save(); }
            runner.SaveStereo(s);
            found = null;
            Log.Write("Stereo Sound settings saved");
            return Results.Ok(new { });
        });
        IResult Begun(bool yes) => yes ? Results.Ok(new { }) : Web.No("Something is running already.");
        void Tell(string text, bool good) { said = text; well = good; }
        app.MapPost("/api/stereo/redo", () =>
        {
            var s = runner.Settings.Stereo.In(runner.Settings.Stereo.Language, true);
            s.Change(s.Language, true, DateTime.Now);
            runner.SaveStereo(s);
        });
        app.MapPost("/api/stereo/check", () => Begun(runner.Ask("Checking the library", ct => { using var plex = new PlexApi(); return Stereo.Find(runner.Settings.Stereo, plex, runner.Progress, ct); }, (all, wrong) =>
        {
            found = all;
            Tell(wrong ?? (all == null ? "Cancelled." : all.Count == 0 ? "There's nothing to do in the libraries and folders you've picked." : $"{all.Count(x => x.New):N0} to have a new stereo track, and {all.Count(x => !x.New):N0} only to have their language put first (these are quick)."), wrong == null);
        })));
        app.MapPost("/api/stereo/start", () => Stereo.FindTools(runner.Settings.Stereo.FFmpeg) == null ? Web.No($"{NoTools} {ToolsHelp}") : (runner.Settings.Stereo.Only?.Count ?? 0) == 0 ? Web.No("Pick at least one library first.") : Begun(runner.AddStereo(false)));
        // (only one that the check found: a path from the page is never taken as it is)
        app.MapPost("/api/stereo/one", (Film f) =>
        {
            if (found?.FirstOrDefault(i => i.File == f.File) is not StereoItem i) return Web.No("Choose Check Library first, then one of those it finds.");
            var s = runner.Settings.Stereo;
            return Begun(runner.Ask("Adding stereo sound", ct => Stereo.One(i.File, i.Title, s.In(i.Language), runner.Progress, ct), (why, wrong) =>
            {
                if (why == "") found = found?.Where(x => x != i).ToList();
                Tell(wrong != null ? "The film is as it was. " + wrong : why == null ? "Cancelled. The film is as it was." : why != "" ? $"Nothing was done. {why}." : $"{i.Title} is done. Play it in Plex, on something with stereo sound. (Plex may take a minute to notice it.) The original is kept for {Stereo.OneDays(s)} days, and can be put back below.", wrong == null);
            }));
        });
        // (those that needed nothing are left out: there can be thousands)
        app.MapGet("/api/stereo/done", () => Stereo.Records().Where(x => x.r.Result != "skipped").Take(300).Select(x => new { x.file, title = x.r.Title, when = Text.When(x.r.At), how = Stereo.How(x.r), good = x.r.Result != "failed", back = x.r.Kept != null }));
        app.MapPost("/api/stereo/back", (Film f) => Begun(runner.Ask("Putting an original back", ct => { Stereo.PutBack(f.File); return ""; }, (_, wrong) => Tell(wrong ?? "The original is back.", wrong == null))));
        app.MapPost("/api/stereo/retry", () => { int n = Stereo.RetryFailed(); return new { text = n == 0 ? "There are none that were left as they were after two tries." : $"{n:N0} will be tried again the next time stereo sound runs." }; });
    }
}

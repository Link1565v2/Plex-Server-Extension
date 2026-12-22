using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlexBackupApp;

/// <summary>A playlist in a file: one of this app's CSVs, or any CSV or M3U StormAmp could import.</summary>
public class SavedPlaylist
{
    [JsonPropertyName("file")] public string File { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "audio";     // audio, video or photo
    [JsonPropertyName("items")] public int Items { get; set; }
    [JsonPropertyName("error")] public string Error { get; set; }
    public bool Smart { get; set; }
}

/// <summary>One line of a playlist, and what it was found to be. Status: exact, high (sure), review (to ask about), none.</summary>
public class Entry
{
    [JsonPropertyName("display")] public string Display { get; set; }
    [JsonPropertyName("path")] public string Path { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; }
    [JsonPropertyName("method")] public string Method { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; }
    [JsonPropertyName("candidates")] public List<string> Candidates { get; set; } = new();
    /// <summary>What goes in the playlist: the match when it's sure, else what the person picks (null: left out).</summary>
    [JsonIgnore] public string Choice { get; set; }
}

public class FoundPlaylist
{
    [JsonPropertyName("file")] public string File { get; set; }
    [JsonPropertyName("entries")] public List<Entry> Entries { get; set; } = new();
    [JsonIgnore] public SavedPlaylist List { get; set; }
}

public record FoundAll(List<FoundPlaylist> Lists, Dictionary<string, string> Names);

/// <summary>Runs match.py: StormAmp's own reading and matching of playlists, so both programs find the same songs.</summary>
public static class Matcher
{
    static string Folder => Env.Matching ?? System.IO.Path.Combine(AppContext.BaseDirectory, "matching");

    static T Ask<T>(object ask, CancellationToken ct)
    {
        string py = System.IO.Path.Combine(Folder, @"python\python.exe"), script = System.IO.Path.Combine(Folder, "match.py");
        if (!File.Exists(py) || !File.Exists(script)) throw new BackupException($"The part that reads playlists isn't in {Folder}. Install Plex Server Extension again.");
        var psi = new ProcessStartInfo(py) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in new[] { "-I", "-B", script }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        using var _ = ct.Register(() => { try { p.Kill(true); } catch { } });
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        try { using (var s = p.StandardInput.BaseStream) JsonSerializer.Serialize(s, ask); }
        catch (IOException) { }                 // (it ended early: what it said is below)
        p.WaitForExit();
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) { Log.Write("match.py: " + e.Result.Trim()); throw new BackupException("The playlists couldn't be read (the Activity tab has the details)."); }
        return JsonSerializer.Deserialize<T>(o.Result);
    }

    public static List<SavedPlaylist> Read(IEnumerable<string> files, CancellationToken ct) => Ask<List<SavedPlaylist>>(new { @do = "read", files }, ct);

    public static List<FoundPlaylist> Match(IEnumerable<SavedPlaylist> lists, Dictionary<string, List<Dictionary<string, object>>> library, CancellationToken ct) =>
        Ask<List<FoundPlaylist>>(new { @do = "match", files = lists.Select(l => new { file = l.File, type = l.Type }), library }, ct);
}

/// <summary>Makes playlists again from files, always as new ones: those in Plex are never changed or replaced. With StormAmp
/// installed music ones are its job (Import, in its Edit Mode); it has no film or TV ones, so those are still done here.</summary>
public static class PlaylistRestore
{
    public record Made(string Title, int Added, List<string> LeftOut, string Note, string Problem);

    /// <summary>The playlists in one of this app's backups, with the titles and kinds noted when it was made.</summary>
    public static List<SavedPlaylist> In(BackupItem b, CancellationToken ct)
    {
        // (each once: from its CSV, which says more, or else its M3U8)
        var files = Directory.GetFiles(b.Path, "*.csv").Concat(Directory.GetFiles(b.Path, "*.m3u8")).DistinctBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        var lists = Matcher.Read(files.Order(), ct);
        foreach (var l in lists)
            if (b.Info?.Playlists.Find(x => x.File == Path.GetFileName(l.File)) is SavedPlaylist known) { l.Title = known.Title; l.Smart = known.Smart; if (known.Type is "audio" or "video" or "photo") l.Type = known.Type; }
        return lists;
    }

    static readonly Dictionary<string, (string library, int[] types)[]> Where = new()
    {
        ["audio"] = new[] { ("artist", new[] { 10 }) },
        ["video"] = new[] { ("movie", new[] { 1 }), ("show", new[] { 4 }) },
        ["photo"] = new[] { ("photo", new[] { 13 }) },
    };

    static Dictionary<string, object> Track(JsonElement m)
    {
        string G(string n) => PlexApi.Get(m, n);
        string by = G("grandparentTitle");
        return new()
        {
            ["ratingKey"] = G("ratingKey"), ["title"] = G("title"), ["artist"] = G("originalTitle") is { Length: > 0 } o && G("type") == "track" ? o : by,
            ["albumArtist"] = by, ["album"] = G("parentTitle"), ["duration"] = long.TryParse(G("duration"), out long d) ? d : 0, ["file"] = PlexApi.FileOf(m)
        };
    }

    public static FoundAll Find(List<SavedPlaylist> pick, Progress p, CancellationToken ct)
    {
        if (StormAmp.Folder != null && pick.Any(l => l.Type == "audio")) throw new BackupException("StormAmp is installed, so it restores music playlists.");
        using var plex = new PlexApi();
        var library = new Dictionary<string, List<Dictionary<string, object>>>();
        var sections = plex.Sections(ct);
        foreach (string type in pick.Select(l => l.Type).Distinct())
        {
            var all = library[type] = new();
            foreach (var (lib, types) in Where[type])
                foreach (var s in sections.Where(s => s.type == lib))
                    foreach (int t in types)
                    {
                        p.Start($"Reading your Plex library: {s.title}…");
                        all.AddRange(plex.All($"/library/sections/{s.key}/all?type={t}", ct).Select(Track));
                    }
        }
        p.Start("Finding what's in the playlists…");
        var found = Matcher.Match(pick, library, ct);
        foreach (var (f, l) in found.Zip(pick))
        {
            f.List = l;
            foreach (var e in f.Entries) e.Choice = e.Status is "exact" or "high" ? e.Key : null;
        }
        var used = found.SelectMany(f => f.Entries).SelectMany(e => e.Candidates).ToHashSet();
        var names = library.Values.SelectMany(x => x).Where(t => used.Contains((string)t["ratingKey"])).GroupBy(t => (string)t["ratingKey"])
            .ToDictionary(g => g.Key, g => { var t = g.First(); return string.Join("  –  ", new[] { t["title"], t["artist"], t["album"] }.Cast<string>().Where(x => x != "")) + $"  ({TimeSpan.FromMilliseconds((long)t["duration"]):h\\:mm\\:ss})"; });
        return new FoundAll(found, names);
    }

    /// <summary>The title, or "Title (1)" and so on if Plex has it, as StormAmp does.</summary>
    public static string FreeTitle(string title, ICollection<string> taken)
    {
        string name = title;
        for (int n = 1; taken.Contains(name); n++) name = $"{title} ({n})";
        return name;
    }

    public static List<Made> Make(FoundAll found, Progress p, CancellationToken ct)
    {
        using var plex = new PlexApi();
        var done = new List<Made>();
        p.Start("Making the playlists…");
        var taken = plex.All("/playlists", ct).Select(l => PlexApi.Get(l, "title")).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var f in found.Lists)
        {
            string was = f.List.Title;
            if (ct.IsCancellationRequested) { done.Add(new Made(was, 0, new(), null, "Cancelled before this one")); continue; }
            var left = f.Entries.Where(e => e.Choice == null).Select(e => $"{e.Display}  |  {e.Path}").ToList();
            var all = f.Entries.Where(e => e.Choice != null).Select(e => e.Choice).ToList();
            var ids = all.Distinct().ToList();              // (Plex can't hold the same thing twice in a playlist)
            if (ids.Count == 0) { done.Add(new Made(was, 0, left, null, "None of it was found in Plex")); continue; }
            string title = FreeTitle(was, taken), id = null;
            p.Stage = $"Making “{title}”…";
            try
            {
                id = plex.Create(title, f.List.Type, ids.Take(PlexApi.Chunk), ct);
                for (int i = PlexApi.Chunk; i < ids.Count; i += PlexApi.Chunk) plex.Add(id, ids.Skip(i).Take(PlexApi.Chunk), ct);
                var have = plex.All($"/playlists/{id}/items", ct).Select(m => PlexApi.Get(m, "ratingKey")).ToList();
                string note = have.SequenceEqual(ids) ? null : have.Count == ids.Count ? "not in quite the same order" : $"Plex only took {have.Count:N0} of {ids.Count:N0}";
                if (all.Count > ids.Count) note = (note == null ? "" : note + ", ") + $"{all.Count - ids.Count:N0} repeated left out (Plex can't hold the same thing twice)";
                taken.Add(title);
                done.Add(new Made(title, have.Count, left, note, null));
            }
            catch (Exception e) when (e is BackupException or HttpRequestException or JsonException or OperationCanceledException)
            {
                string why = ct.IsCancellationRequested ? "Cancelled" : e.Message.TrimEnd('.');
                // (only ever the one just made here, by the number Plex gave it)
                if (id != null) try { plex.Remove(id); } catch (Exception x) { why += $". Part of it is in Plex as “{title}”: delete it there ({x.Message.TrimEnd('.')})"; }
                done.Add(new Made(was, 0, new(), null, why));
            }
        }
        return done;
    }

    /// <summary>In words. The full list of what was left out goes in a file of its own.</summary>
    public static (string text, bool good) Say(List<Made> made, string reportFile)
    {
        var sb = new StringBuilder();
        var ok = made.Where(m => m.Problem == null).ToList();
        sb.Append(ok.Count == 0 ? "No playlists were restored." : $"Restored {ok.Count} playlist{(ok.Count == 1 ? "" : "s")}:");
        foreach (var m in ok.Take(15)) sb.Append($"\n•  {m.Title}: {m.Added:N0} item{(m.Added == 1 ? "" : "s")}" + (m.LeftOut.Count > 0 ? $", {m.LeftOut.Count:N0} not found or left out" : "") + (m.Note == null ? "" : ", " + m.Note));
        if (ok.Count > 15) sb.Append($"\n…and {ok.Count - 15} more");
        foreach (var m in made.Where(m => m.Problem != null).Take(10)) sb.Append($"\n\nNot restored: {m.Title}. {m.Problem}.");
        var missing = made.Where(m => m.LeftOut.Count > 0).ToList();
        if (missing.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(reportFile));
            File.WriteAllLines(reportFile, missing.SelectMany(m => m.LeftOut.Prepend(m.Title + ":").Append("")), new UTF8Encoding(true));
            sb.Append($"\n\nWhat was left out is listed in:\n{reportFile}");
        }
        return (sb.ToString(), missing.Count == 0 && ok.Count == made.Count);
    }
}

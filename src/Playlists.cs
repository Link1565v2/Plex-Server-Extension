using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>StormAmp Server on this PC: when it's there, playlists are its job.</summary>
public static class StormAmp
{
    const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7D04A6E-3C21-4F8B-9E5A-2D61C8F0A947}_is1";
    public const string Url = "http://127.0.0.1:8765/";

    /// <summary>Its program folder, or null when it isn't installed.</summary>
    public static string Folder
    {
        get
        {
            if (Env.StormAmpFolder != null) return Env.StormAmpFolder == "none" ? null : Env.StormAmpFolder;
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var k = root.OpenSubKey(Uninstall);
                    if (Has(k?.GetValue("InstallLocation") as string) is string f) return f;
                }
            // (as a service: "C:\Program Files\StormAmp Server\StormAmpService.exe")
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\StormAmp"))
                if (k?.GetValue("ImagePath") is string image && Regex.Match(image, "^\"?(.+?\\.exe)", RegexOptions.IgnoreCase) is { Success: true } m
                    && Has(Path.GetDirectoryName(m.Groups[1].Value)) is string s) return s;
            return null;
        }
    }

    static string Has(string folder) => !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, "StormAmp.exe")) ? folder.TrimEnd('\\') : null;

    /// <summary>How its playlist backups are going: (good, in words).</summary>
    public static (bool good, string text) Report(string folder)
    {
        const string look = " Look in StormAmp under Settings › Playlist Backups.";
        try
        {
            string note = Path.Combine(folder, "data-folder.txt");
            string data = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
            if (data == "") data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StormAmp");
            string f = Path.Combine(data, "playlistbackups.json");
            if (!File.Exists(f)) return (false, "StormAmp hasn't backed up any playlists yet." + look);
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            DateTime? newest = null;
            int lists = 0;
            string failed = null;
            if (doc.RootElement.TryGetProperty("people", out var people))
                foreach (var one in people.EnumerateObject())
                {
                    var v = one.Value;
                    if (v.TryGetProperty("at", out var at))
                    {
                        var d = DateTimeOffset.FromUnixTimeMilliseconds((long)(at.GetDouble() * 1000)).LocalDateTime;
                        if (newest == null || d > newest) newest = d;
                    }
                    if (v.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False) failed = v.TryGetProperty("name", out var n) ? n.GetString() : one.Name;
                    if (v.TryGetProperty("playlists", out var c)) lists += c.GetInt32();
                }
            if (newest == null) return (false, "StormAmp hasn't backed up any playlists yet." + look);
            if (failed != null) return (false, $"StormAmp's last playlist backup for {failed} failed." + look);
            if (DateTime.Now - newest > TimeSpan.FromDays(3)) return (false, $"StormAmp hasn't backed up playlists since {Text.When(newest)}." + look);
            return (true, $"StormAmp looks after these. Last: {Text.When(newest)}, {lists} playlist{(lists == 1 ? "" : "s")}.");
        }
        catch (Exception e) { return (false, "StormAmp looks after these, but how they're going couldn't be read: " + e.Message); }
    }
}

/// <summary>This PC's Plex Media Server, as its owner.</summary>
public class PlexApi : IDisposable
{
    public const int Chunk = 150;       // items in one request, so its address isn't too long (as StormAmp)
    readonly HttpClient http;
    string machine;

    public PlexApi()
    {
        string token = Plex.Token;
        if (string.IsNullOrEmpty(token)) throw new BackupException("Plex Media Server isn't signed in on this PC, so its playlists can't be reached.");
        http = new HttpClient { BaseAddress = new Uri(Env.PlexUrl), Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        http.DefaultRequestHeaders.Add("X-Plex-Token", token);
    }

    public void Dispose() => http.Dispose();

    public static string Get(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : "";

    public static string FileOf(JsonElement m) =>
        m.TryGetProperty("Media", out var media) && media.GetArrayLength() > 0 && media[0].TryGetProperty("Part", out var part) && part.GetArrayLength() > 0 ? Get(part[0], "file") : "";

    /// <summary>Plex's answer, its MediaContainer (default for an empty one).</summary>
    JsonElement Send(HttpMethod method, string path, CancellationToken ct, int at = -1)
    {
        using var req = new HttpRequestMessage(method, path);
        if (at >= 0)
        {
            req.Headers.Add("X-Plex-Container-Start", at.ToString());
            req.Headers.Add("X-Plex-Container-Size", "500");
        }
        HttpResponseMessage res;
        try { res = http.Send(req, ct); }
        catch (HttpRequestException) { throw new NoPlexException("Plex Media Server isn't answering. Is it running?"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new NoPlexException("Plex Media Server took too long to answer."); }
        using (res)
        {
            if ((int)res.StatusCode == 401) throw new NoPlexException("Plex refused the sign-in saved on this PC. Sign in to Plex Media Server again.");
            if (!res.IsSuccessStatusCode) throw new NoPlexException($"Plex answered with error {(int)res.StatusCode}.");
            using var r = new StreamReader(res.Content.ReadAsStream(ct));
            string body = r.ReadToEnd();
            if (!body.TrimStart().StartsWith('{')) return default;
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("MediaContainer", out var mc) ? mc.Clone() : default;
        }
    }

    public List<JsonElement> All(string path, CancellationToken ct)
    {
        var all = new List<JsonElement>();
        while (true)
        {
            var mc = Send(HttpMethod.Get, path, ct, all.Count);
            if (mc.ValueKind != JsonValueKind.Object) throw new BackupException("Plex's answer couldn't be read.");
            int before = all.Count;
            if (mc.TryGetProperty("Metadata", out var m)) all.AddRange(m.EnumerateArray());
            int total = mc.TryGetProperty("totalSize", out var t) ? t.GetInt32() : all.Count;
            if (all.Count >= total) return all;
            if (all.Count == before) throw new BackupException($"Plex only gave {all.Count} of {total} items.");
        }
    }

    public List<(string key, string type, string title)> Sections(CancellationToken ct) =>
        Send(HttpMethod.Get, "/library/sections", ct).TryGetProperty("Directory", out var d) ? d.EnumerateArray().Select(x => (Get(x, "key"), Get(x, "type"), Get(x, "title"))).ToList() : new();

    /// <summary>It's looking through a library at this moment.</summary>
    public bool Scanning(CancellationToken ct) => Send(HttpMethod.Get, "/library/sections", ct) is { ValueKind: JsonValueKind.Object } mc && mc.TryGetProperty("Directory", out var d)
        && d.EnumerateArray().Any(x => x.TryGetProperty("refreshing", out var r) && (r.ValueKind == JsonValueKind.True || r.ToString() == "1"));

    /// <summary>The files being watched now.</summary>
    public HashSet<string> Playing(CancellationToken ct)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static IEnumerable<JsonElement> In(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var all) ? all.EnumerateArray() : Enumerable.Empty<JsonElement>();
        // (what a session says of its file can be of the converted copy, so the item itself is asked)
        foreach (var m in In(Send(HttpMethod.Get, "/status/sessions", ct), "Metadata"))
            if (Get(m, "type") is "movie" or "episode" && Get(m, "ratingKey") is { Length: > 0 } id)
                foreach (var part in In(Send(HttpMethod.Get, "/library/metadata/" + id, ct), "Metadata").SelectMany(x => In(x, "Media")).SelectMany(x => In(x, "Part"))) files.Add(Get(part, "file"));
        return files;
    }

    /// <summary>Has Plex look at one folder again. Not worth failing over: it looks by itself in time.</summary>
    public void Look(string section, string folder, CancellationToken ct)
    {
        try { Send(HttpMethod.Get, $"/library/sections/{section}/refresh?path={Uri.EscapeDataString(folder)}", ct); }
        catch (BackupException e) { Log.Write("Plex couldn't be asked to look at " + folder + ": " + e.Message); }
    }

    string Uri_(IEnumerable<string> ids, CancellationToken ct)
    {
        machine ??= Get(Send(HttpMethod.Get, "/identity", ct), "machineIdentifier");
        return Uri.EscapeDataString($"server://{machine}/com.plexapp.plugins.library/library/metadata/{string.Join(",", ids)}");
    }

    /// <summary>A new playlist: its number.</summary>
    public string Create(string title, string type, IEnumerable<string> ids, CancellationToken ct)
    {
        var mc = Send(HttpMethod.Post, $"/playlists?type={type}&title={Uri.EscapeDataString(title)}&smart=0&uri={Uri_(ids, ct)}", ct);
        string id = mc.ValueKind == JsonValueKind.Object && mc.TryGetProperty("Metadata", out var m) && m.GetArrayLength() > 0 ? Get(m[0], "ratingKey") : "";
        return id != "" ? id : throw new BackupException("Plex didn't say it made the playlist: look for it there");
    }

    public void Add(string id, IEnumerable<string> ids, CancellationToken ct) => Send(HttpMethod.Put, $"/playlists/{id}/items?uri={Uri_(ids, ct)}", ct);
    public void Remove(string id) => Send(HttpMethod.Delete, $"/playlists/{id}", CancellationToken.None);
}

/// <summary>Without StormAmp: each playlist of the server's owner as a CSV (StormAmp can import it) and an M3U8 file.</summary>
public static class PlaylistJob
{
    record Item(string Order, string Id, string Title, string Type, long Ms, string File, string By);

    static string Get(JsonElement e, string name) => PlexApi.Get(e, name);

    static string Csv(string s) => s.IndexOfAny(new[] { ',', '"' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    static string Line(string s) => Regex.Replace(s ?? "", @"[\r\n\v\f\u001c-\u001e\u0085\u2028\u2029]+", " ");

    static string FileName(string s)
    {
        s = Regex.Replace(Regex.Replace(s ?? "", @"[\\/?*:""<>|\u0000-\u001f]", ""), " {2,}", " ").Trim(' ', '.');
        return s == "" ? "Playlist" : s.Length > 120 ? s[..120].Trim(' ', '.') : s;
    }

    public static Outcome Run(Settings s, Progress p, CancellationToken ct)
    {
        if (StormAmp.Folder != null) throw new BackupException("StormAmp is installed, so it looks after the playlist backups.");
        string folder = s.Folders(Kind.Playlists)[0];
        if (BackupJob.WhyNotFolder(folder) is string why) throw new BackupException(why);
        if (!s.PlaylistCsv && !s.PlaylistM3u) throw new BackupException("Neither CSV nor M3U8 files are ticked in Settings, so there's nothing to make.");
        var info = new BackupInfo { Kind = Kind.Playlists, Started = DateTime.Now };
        string final = Path.Combine(folder, Backups.NewName(Kind.Playlists, info.Started)), partial = final + Backups.Partial;
        p.Start("Reading the playlists…");
        using var plex = new PlexApi();
        try
        {
            var all = plex.All("/playlists", ct);
            var lists = all.Where(l => s.Wants(Get(l, "ratingKey"))).ToList();
            if (lists.Count == 0 && all.Count > 0) throw new BackupException("None of the playlists chosen in Settings is in Plex any more.");
            // (not a failure, and not worth a notice every day)
            if (all.Count == 0) throw new NothingException("Plex has no playlists to back up.");
            Directory.CreateDirectory(partial);
            Backups.Mark(partial);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int good = 0;
            foreach (var l in lists)
            {
                ct.ThrowIfCancellationRequested();
                string title = Get(l, "title");
                p.Stage = $"Saving “{title}”…";
                try
                {
                    var items = new List<Item>();
                    foreach (var m in plex.All($"/playlists/{Get(l, "ratingKey")}/items", ct))
                    {
                        string file = PlexApi.FileOf(m);
                        if (file == "") continue;
                        items.Add(new Item(Get(m, "playlistItemID"), Get(m, "ratingKey"), Line(Get(m, "title")), Get(m, "type"),
                            long.TryParse(Get(m, "duration"), out long d) ? d : 0, Line(file), Line(Get(m, "grandparentTitle"))));
                    }
                    if (items.Count == 0) continue;
                    string name = FileName(title);
                    for (int n = 2; !used.Add(name); n++) name = $"{FileName(title)} ({n})";
                    if (s.PlaylistCsv) File.WriteAllLines(Path.Combine(partial, name + ".csv"),
                        items.Select(i => string.Join(",", i.Order, i.Id, Csv(i.Title), i.Type, i.Ms, Csv(i.File)))
                             .Prepend("playlist_order,metadata_id,title,metadata_type,duration_ms,file_path"), new UTF8Encoding(true));
                    if (s.PlaylistM3u) File.WriteAllLines(Path.Combine(partial, name + ".m3u8"),
                        items.SelectMany(i => new[] { $"#EXTINF:{(i.Ms > 0 ? i.Ms / 1000 : -1)},{(i.By == "" ? "" : i.By + " - ")}{i.Title}", i.File })
                             .Prepend("#EXTM3U"), new UTF8Encoding(false));
                    info.Playlists.Add(new SavedPlaylist { File = name + (s.PlaylistCsv ? ".csv" : ".m3u8"), Title = title, Type = Get(l, "playlistType"), Smart = Get(l, "smart") is "True" or "true" or "1", Items = items.Count });
                    good++;
                }
                catch (Exception e) when (e is BackupException or HttpRequestException or JsonException)
                {
                    info.Warnings.Add($"“{title}” couldn't be saved: {e.Message}");
                }
            }
            if (good == 0) throw info.Warnings.Count > 0 ? new BackupException(info.Warnings[0]) : new NothingException("The playlists in Plex are all empty, so there's nothing to back up.");
            Backups.Unmark(partial);
            (info.Files, info.Bytes) = Files.Measure(partial);
            info.Finished = DateTime.Now;
            Store.SaveTo(Path.Combine(partial, Backups.InfoFile), info);
            Directory.Move(partial, final);
        }
        catch
        {
            if (Directory.Exists(partial)) try { Directory.Delete(partial, true); } catch { }
            throw;
        }
        if (info.Warnings.Count == 0) Backups.Prune(s.Folders(Kind.Playlists), Kind.Playlists, s.KeepPlaylists, false, p, ct);
        return new Outcome(final, info);
    }
}

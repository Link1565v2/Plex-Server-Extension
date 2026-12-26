using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace PlexBackupApp;

/// <summary>The Stereo Sound page's choices.</summary>
public class StereoSettings
{
    public bool On { get; set; }                         // every night, by itself
    public int From { get; set; } = 60;                  // minutes after midnight
    public int To { get; set; } = 6 * 60;
    public double Level { get; set; } = 0.30;            // the front and surround channels, next to the voices at 1
    public int Kbps { get; set; } = 256;
    public bool First { get; set; } = true;              // the new track is first, and the one that plays by default
    public bool Convert { get; set; }                    // AVIs and other old types too, which become MKVs
    public int AtOnce { get; set; } = 3;                 // files (each keeps a processor core or so busy)
    // (English unless it's said: settings from before there was a choice don't say. A new install's are given the computer's own: Settings.Load)
    public string Language { get; set; } = Languages.English;
    public bool English { get; set; } = true;            // that language plays first, where a file has it (it was only ever English when this was named)
    public bool Reorder { get; set; }                   // ...even where that's all there is to do, and Plex would pick it anyway
    public int KeepDays { get; set; } = 7;               // the originals; 0: not kept
    public List<string> Skip { get; set; } = new();      // libraries left alone, by Plex's number
    public List<string> Only { get; set; }               // ...or the only ones done, where they have to be picked (on Linux)
    public bool Does(string library) => Only != null ? Only.Contains(library) : !Skip.Contains(library);
    public string FFmpeg { get; set; } = "";             // its folder; empty: found by itself
    /// <summary>When the language is changed for new films only: what those already there go on with, the oldest first.</summary>
    public List<StereoEarlier> Earlier { get; set; } = new();
    /// <summary>When it's changed for those already there too: one with a stereo track in another language gets one in this.</summary>
    public bool Redo { get; set; }

    /// <summary>The same with another language, for a film that goes on with an earlier one.</summary>
    public StereoSettings In(string language, bool copy = false) { if (language == Language && !copy) return this; var s = (StereoSettings)MemberwiseClone(); s.Language = language; return s; }

    /// <summary>Changes the language: for the films already there as well, or only for those that come from now on.</summary>
    public void Change(string language, bool all, DateTime now)
    {
        if (all) { Earlier = new(); Redo = true; }
        else Earlier = Earlier.Append(new StereoEarlier { Language = Language, Until = now }).ToList();
        Language = language;
    }

    public bool Within(DateTime t) { int m = t.Hour * 60 + t.Minute; return From == To || (From < To ? m >= From && m < To : m >= From || m < To); }
    /// <summary>What decides whether a file needs anything: files are looked at again when it changes.</summary>
    public string Rule => $"2{(English ? "e" : "")}{(English && Reorder ? "o" : "")}{(Convert ? "c" : "")}{(Language == Languages.English ? "" : "-" + Language)}";
    /// <summary>The language in such a rule.</summary>
    public static string LanguageIn(string rule) => rule.IndexOf('-') is > 0 and int at ? rule[(at + 1)..] : Languages.English;
    /// <summary>The next time the night's hours begin.</summary>
    public DateTime NextStart(DateTime after) { var d = after.Date.AddMinutes(From); return d > after ? d : d.AddDays(1); }
}

public class StereoEarlier
{
    public string Language { get; set; } = Languages.English;
    public DateTime Until { get; set; }                  // films there before this
}

/// <summary>What was done about one file, and how the file was then: one that's changed since is looked at afresh.</summary>
public class StereoRecord
{
    public string Title { get; set; } = "";
    public string Result { get; set; } = "";             // done, skipped, failed, back (the original was put back)
    public string Why { get; set; } = "";
    public DateTime At { get; set; }
    public long Size { get; set; }
    public long Ticks { get; set; }
    public int Tries { get; set; }
    public string Rule { get; set; }
    public string Kept { get; set; }                     // where the original is
    public string Was { get; set; }                      // the original's name, when it's become an MKV
    public DateTime? KeepUntil { get; set; }
}

public class StereoLoose
{
    public string Kept { get; set; }
    public DateTime Until { get; set; }
}

public class StereoBook
{
    public Dictionary<string, StereoRecord> Files { get; set; } = new(Os.NameOrder);
    /// <summary>Kept originals whose film has since been replaced by something else: they still go when their time's up.</summary>
    public List<StereoLoose> Loose { get; set; } = new();
    public DateTime? Checked { get; set; }
    public int Left { get; set; }
}

/// <summary>Being worked on now: on disk, so one that's cut short (a power cut, say) is put right at the next start.</summary>
public class StereoNow
{
    public string File { get; set; }
    public string Target { get; set; }                   // the new file's name: the same, unless it's becoming an MKV
    public string Partial { get; set; }
    public string Old { get; set; }                      // where the original goes while they're swapped
}

/// <param name="New">It gets a new track (else it's only that a language is put first).</param>
public record StereoItem(string File, string Title, string Section, bool New, string Language = Languages.English);

/// <summary>Not a fault of the file's: it's looked at again next time.</summary>
public class LaterException(string message) : BackupException(message);
public class FullException(string message) : BackupException(message);

/// <summary>Adds a stereo track with clear voices to films and episodes whose sound is surround. The recipe is the
/// handover's of 20 Dec 2026: the centre (voices) at full, the rest turned down, then an even loudness. Everything else is
/// copied as it is. The new file only takes the original's place once its picture and sound are shown to be the same,
/// byte for byte, as the original's.</summary>
public static class Stereo
{
    public const string Marker = "dialogue boost", TrackTitle = "Stereo (dialogue boost)", KeptFolder = "StormKeeper Originals", OldKeptFolder = "Plex Server Extension Originals";     // (the old one: before 1.13.0)
    const string BookFile = "stereo.json", NowFile = "stereo-now", HashFile = "stereo-hash", Partial = ".stereo-partial", Old = ".stereo-old";
    static readonly string[] Same = { ".mkv", ".mp4", ".m4v" };
    static readonly string[] ToMkv = { ".avi", ".divx", ".wmv", ".asf", ".mpg", ".mpeg", ".ts", ".m2ts", ".mov", ".flv", ".webm" };
    static readonly object gate = new();
    static StereoBook book;

    static string Ext(string file) => Path.GetExtension(file).ToLowerInvariant();
    public static bool CanDo(string file) => Same.Contains(Ext(file)) || ToMkv.Contains(Ext(file));
    /// <summary>The older types can't hold the new track (or not well), so they become MKVs of the same name. Only when asked
    /// for: to Plex that's another file, so changes made by hand to its details could be lost.</summary>
    public static string TargetOf(string file) => ToMkv.Contains(Ext(file)) ? Path.ChangeExtension(file, ".mkv") : file;

    static StereoBook Book { get { lock (gate) { if (book == null) { book = Store.Load<StereoBook>(BookFile); book.Files = new(book.Files, Os.NameOrder); } return book; } } }
    static void Save() { lock (gate) Store.Save(BookFile, Book); }
    public static void Forget() { lock (gate) book = null; }        // (for the tests)

    public static List<(string file, StereoRecord r)> Records() { lock (gate) return Book.Files.Select(f => (f.Key, f.Value)).OrderByDescending(f => f.Value.At).ToList(); }
    /// <summary>How one went, for the list of what's been done.</summary>
    public static string How(StereoRecord r) => r.Result == "done" ? r.Kept != null ? $"{(r.Why == "" ? "Done" : r.Why)}. Original kept until {r.KeepUntil:d MMM}" : r.Why == "" ? "Done" : r.Why : r.Result == "back" ? "The original was put back" : "Left as it was: " + r.Why;
    public static (int done, int failed, int left, DateTime? at) Counts() { lock (gate) return (Book.Files.Values.Count(r => r.Result == "done"), Book.Files.Values.Count(r => r.Result == "failed"), Book.Left, Book.Checked); }

    // ------------------------------------------------------------ ffmpeg
    public static string FindTools(string chosen)
    {
        static bool Has(string d) => !string.IsNullOrWhiteSpace(d) && File.Exists(Path.Combine(d, Os.Program("ffmpeg"))) && File.Exists(Path.Combine(d, Os.Program("ffprobe")));
        if (!string.IsNullOrWhiteSpace(chosen)) return Has(chosen) ? chosen : null;
        return new[] { Path.Combine(AppContext.BaseDirectory, "ffmpeg"), AppContext.BaseDirectory }.Concat(Os.ProgramPlaces()).FirstOrDefault(Has);   // (the setup puts one in ffmpeg)
    }

    static (int code, string output, string error) Run(string exe, IEnumerable<string> args, CancellationToken ct, Action<string> line = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }       // (it may have ended already)
        p.StandardInput.Close();
        var output = new System.Text.StringBuilder();
        var last = new Queue<string>();
        using var stop = ct.Register(() => { try { p.Kill(true); } catch (Exception) { } });
        // Stuck (a share that's stopped answering, say): it says nothing and reads and writes nothing for this long. Ended,
        // or the job would never finish and no backup could start.
        long seen = Environment.TickCount64;
        ulong moved = 0;
        bool stuck = false;
        int every = (int)Math.Clamp(Stall.TotalMilliseconds / 3, 200, 30_000);
        using var watch = new System.Threading.Timer(_ =>
        {
            try
            {
                ulong now = Os.Moved(p) ?? moved;
                if (now != moved) { moved = now; Interlocked.Exchange(ref seen, Environment.TickCount64); }
                else if (Environment.TickCount64 - Interlocked.Read(ref seen) > Stall.TotalMilliseconds) { stuck = true; p.Kill(true); }
            }
            catch (Exception) { }       // (it has ended)
        }, null, every, every);
        var err = Task.Run(() => { while (p.StandardError.ReadLine() is string s) { Interlocked.Exchange(ref seen, Environment.TickCount64); if (s.Trim() != "") { last.Enqueue(s.Trim()); if (last.Count > 6) last.Dequeue(); } } });
        while (p.StandardOutput.ReadLine() is string s) { Interlocked.Exchange(ref seen, Environment.TickCount64); if (line != null) line(s); else output.AppendLine(s); }
        p.WaitForExit();
        err.Wait();
        watch.Dispose();
        ct.ThrowIfCancellationRequested();
        if (stuck) throw new BackupException($"{Path.GetFileNameWithoutExtension(exe)} stopped getting anywhere for {Stall.TotalMinutes:0} minutes, so it was ended.");
        return (p.ExitCode, output.ToString(), string.Join(" / ", last));
    }

    /// <summary>How long ffmpeg may say and do nothing before it's taken to be stuck.</summary>
    public static TimeSpan Stall = TimeSpan.FromMinutes(10);
    /// <summary>How long a run waits for a Plex that isn't answering (it may be restarting or updating itself), and how often it asks.</summary>
    public static TimeSpan PlexWait = TimeSpan.FromMinutes(10), PlexAsk = TimeSpan.FromSeconds(15);

    // ------------------------------------------------------------ what's in a file
    public class Track
    {
        public string Kind = "", Codec = "", Title = "", Language = "", Transfer = "";
        public int Channels;
        public bool Default, Forced, Comment, Picture, Dolby;
        public double? Start, Length;
        /// <summary>The fuller language an MKV can give beside the three letters (es-419, say), which ffmpeg doesn't read or copy.</summary>
        public string Fuller = "";
        public int Fit(string choice) => Languages.Fit(choice, Fuller != "" ? Fuller : Language, Title);
        public string Kinds => Languages.KindName(Fuller != "" ? Fuller : Language, Title);
        /// <summary>Its title in the new file. Where only the fuller language says which kind it is, that's put in the title, or it'd be lost.</summary>
        public string KeptTitle => Fuller != "" && Kinds is string k && Languages.KindName(Language, Title) == null ? Title == "" ? k : $"{Title} - {k}" : Title;
    }

    public class Media
    {
        public double Length;
        public int Chapters;
        public List<Track> Tracks = new();
        public List<Track> Of(string kind) => Tracks.Where(t => t.Kind == kind).ToList();
    }

    static double? Num(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var p = s.Split(':');
        double all = 0;
        foreach (var x in p) { if (!double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null; all = all * 60 + d; }
        return all;
    }

    public static Media Probe(string tools, string file, CancellationToken ct)
    {
        var (code, json, error) = Run(Path.Combine(tools, Os.Program("ffprobe")), new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", file }, ct);
        if (code != 0) throw new BackupException("It couldn't be read: " + error);
        using var doc = JsonDocument.Parse(json);
        var m = new Media();
        var root = doc.RootElement;
        if (root.TryGetProperty("format", out var f)) m.Length = Num(PlexApi.Get(f, "duration")) ?? 0;
        if (root.TryGetProperty("chapters", out var ch)) m.Chapters = ch.GetArrayLength();
        if (root.TryGetProperty("streams", out var all))
            foreach (var s in all.EnumerateArray())
            {
                string Tag(string n) { if (s.TryGetProperty("tags", out var tags)) foreach (var t in tags.EnumerateObject()) if (t.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return t.Value.ToString(); return ""; }
                bool Is(string n) => s.TryGetProperty("disposition", out var d) && PlexApi.Get(d, n) == "1";
                string title = Tag("title") is { Length: > 0 } t1 ? t1 : Tag("handler_name");
                m.Tracks.Add(new Track
                {
                    Kind = PlexApi.Get(s, "codec_type"), Codec = PlexApi.Get(s, "codec_name"), Channels = int.TryParse(PlexApi.Get(s, "channels"), out int c) ? c : 0,
                    Title = title, Language = Tag("language") is "und" ? "" : Tag("language"), Default = Is("default"), Forced = Is("forced"), Comment = Is("comment") || title.Contains("commentary", StringComparison.OrdinalIgnoreCase), Picture = Is("attached_pic"),
                    Start = Num(PlexApi.Get(s, "start_time")), Length = Num(PlexApi.Get(s, "duration")) ?? Num(Tag("DURATION")), Transfer = PlexApi.Get(s, "color_transfer"),
                    Dolby = s.TryGetProperty("side_data_list", out var side) && side.EnumerateArray().Any(x => PlexApi.Get(x, "side_data_type").Contains("DOVI configuration"))
                });
            }
        if (Ext(file) == ".mkv" || Mkv.Is(file)) Mkv.Fuller(file, m);
        return m;
    }

    /// <summary>Which dub a track's title says it is, without who made it, its channels or its codec: "2002 5.1 FUNi Original
    /// Dub [JySzE]" and "2002 2.0 FUNi Original Dub [ZeroCool]" are the same one. Empty when it doesn't say.</summary>
    static string DubOf(Track t)
    {
        const System.Text.RegularExpressions.RegexOptions Any = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        if (!System.Text.RegularExpressions.Regex.IsMatch(t.Title, @"\bdub(bed)?\b", Any)) return "";
        string name = System.Text.RegularExpressions.Regex.Replace(t.Title, @"\[[^\]]*\]|\b[1-7]\.[01]\b|\b(e?-?ac-?3|flac|aac|opus|dts(-hd)?|truehd|l?pcm|mono|stereo|surround)\b", " ", Any);
        return System.Text.RegularExpressions.Regex.Replace(name, @"[^\w()]+", " ").Trim().ToLowerInvariant();
    }

    /// <summary>The new file's audio tracks, in order: which of the original's each is, whether it's a new one made from it,
    /// and whether it's marked to play by default.</summary>
    /// <param name="Subtitle">The subtitles to mark as default, by place: -1 for none of them, null to leave them as they are.</param>
    /// <param name="Kinds">Whether titles say which kind of a language it is (never for English, which has none here).</param>
    public record Plan(List<(int from, bool made, bool mark)> Tracks, int? Subtitle = null, bool Kinds = false) { public bool Makes => Tracks.Any(t => t.made); }

    /// <summary>The subtitles that belong with the sound: with the chosen language, only those for the foreign parts and signs
    /// (marked as forced, or called that), else none; with only others, the full ones in the chosen language. Null: leave them.</summary>
    static int? Subtitles(Media m, Track playing, string language)
    {
        var subs = m.Of("subtitle");
        var ours = subs.Where(x => x.Fit(language) >= 0 && !x.Comment).OrderBy(x => x.Fit(language)).ToList();
        bool Named(Track x, string words) => System.Text.RegularExpressions.Regex.IsMatch(x.Title, words, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        bool Signs(Track x) => x.Forced || Named(x, @"\bsigns?\b|\bsongs?\b|\bforced\b|\bforeign\b") && !Named(x, @"\bfull\b|dialog|dialouge|dubtitle");
        if (playing.Language == "" || subs.Count == 0) return null;
        if (playing.Fit(language) >= 0) return ours.Where(Signs).OrderBy(x => x.Fit(language)).ThenByDescending(x => x.Forced).ThenByDescending(x => x.Default).FirstOrDefault() is Track f ? subs.IndexOf(f) : -1;
        return ours.Where(x => !Signs(x)).OrderBy(x => x.Fit(language)).ThenByDescending(x => x.Default).ThenBy(x => Named(x, @"\bSDH\b|\bCC\b")).FirstOrDefault() is Track e ? subs.IndexOf(e) : null;
    }

    /// <summary>What a file needs, or why it needs nothing. New tracks: for the one that plays first, when it's surround, and
    /// for the chosen language, when the file has it only in surround. With that chosen to play first, it's put first and is the
    /// only one marked to play by default, in any file that has it; else the language that plays first stays as it is.
    /// (Plex, choosing tracks by the account's language, plays the first one in it whatever's marked: seen in the whole of a
    /// library of 25,000, in English. So one in surround before one in stereo is what it plays, and it doesn't tell a
    /// language's kinds apart: with Spanish of Spain chosen, a Latin American track can't be left before it.)
    /// Where the tracks in it are different dubs, by their titles, the first stays the one that plays: another dub that's in
    /// stereo isn't put before it, and the new track's made from the first.</summary>
    public static (Plan plan, string whyNot) Think(Media m, StereoSettings s)
    {
        var audio = m.Of("audio");
        if (!m.Of("video").Any(v => !v.Picture)) return (null, "There's no picture in it");
        if (audio.Count == 0) return (null, "There's no sound in it");
        bool Ours(Track a) => a.Title.Contains(Marker, StringComparison.OrdinalIgnoreCase);
        var talk = audio.Where(a => !a.Comment).ToList();
        if (talk.Count == 0) talk = audio;
        var now = talk.FirstOrDefault(a => a.Default) ?? talk[0];
        // (those in the chosen language: of the chosen kind, or else that don't say, or else of another kind)
        var spoken = talk.Where(a => a.Fit(s.Language) >= 0).ToList();
        var ours = spoken.Where(a => a.Fit(s.Language) == spoken.Min(x => x.Fit(s.Language))).ToList();
        bool Chosen(Track a) => ours.Contains(a);
        bool dubs = ours.Where(a => !Ours(a)).Select(DubOf).Where(d => d != "").Distinct().Count() > 1;
        var stereo = ours.Where(a => a.Channels <= 2 && (!dubs || Ours(a) || DubOf(a) == DubOf(ours[0]))).OrderByDescending(Ours).ThenByDescending(a => a.Default).FirstOrDefault();
        // (a track that doesn't say its language may well be in the chosen one, so nothing's put before it)
        bool had = audio.Any(Ours);
        bool again = had && s.Redo && stereo == null && ours.Count > 0;      // (its stereo track is in another language)
        bool behind = s.English && now.Language != "" && (stereo != null && ours[0].Channels > 2 && !(Chosen(now) && now.Channels > 2) || ours.Count > 0 && spoken[0] != ours[0]);
        bool turn = behind || s.English && ours.Count > 0 && !Chosen(now) && now.Language != "";

        var make = new HashSet<int>();
        if (!had && now.Channels > 2) make.Add(audio.IndexOf(now));
        if ((again || !had && !Chosen(now)) && stereo == null && ours.Count > 0) make.Add(audio.IndexOf(ours[0]));
        if (make.Count == 0 && !behind && !(turn && s.Reorder)) return (null, had ? "It already has the stereo track" : "Its sound is already stereo");

        int from = audio.IndexOf(turn ? stereo ?? ours[0] : now);
        bool newLead = s.First && make.Contains(from);
        var order = new List<(int from, bool made)>();
        if (newLead || turn) order.Add((from, newLead));
        for (int i = 0; i < audio.Count; i++)
        {
            if (s.First && make.Contains(i) && !order.Contains((i, true))) order.Add((i, true));
            if (!order.Contains((i, false))) order.Add((i, false));
        }
        if (!s.First) order.AddRange(make.Select(i => (i, true)));
        // (where nothing new leads, the marks stay, but for a new track put before the one it's from: it takes that one's)
        return (new(order.Select((t, at) => (t.from, t.made, newLead || turn ? at == 0
            : t.made ? s.First && audio[t.from].Default : audio[t.from].Default && !(s.First && make.Contains(t.from)))).ToList(), Subtitles(m, audio[from], s.Language), s.Language != Languages.English), null);
    }

    public static string Filter(double level)
    {
        string l = level.ToString("0.###", CultureInfo.InvariantCulture);
        // (the first step fills any gaps with silence, so the sound can't drift from the picture)
        return $"aresample=async=1,aformat=channel_layouts=5.1,pan=stereo|FL=FC+{l}*FL+{l}*BL|FR=FC+{l}*FR+{l}*BR,loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000";
    }

    static readonly string[] Quietly = { "-hide_banner", "-nostdin", "-loglevel", "error", "-progress", "pipe:1", "-y" };
    static readonly string[] HashOnly = { "-map", "0:v?", "-map", "0:a?", "-c", "copy", "-f", "streamhash", "-hash", "md5" };

    /// <summary>A new track's, with the kind of its language when that's known: the next look at the file goes by it.</summary>
    static string NewTitle(Track from, Plan plan) => TrackTitle + (plan.Kinds && from.Kinds is string k ? " - " + k : "");

    public static List<string> Arguments(string from, string to, string hashes, Media m, Plan plan, StereoSettings s)
    {
        var tracks = plan.Tracks;
        bool mkv = Ext(TargetOf(from)) == ".mkv";
        var a = new List<string>(Quietly);
        void Add(params string[] more) => a.AddRange(more);
        if (TargetOf(from) != from) Add("-fflags", "+genpts");       // (AVIs don't say when each picture's shown)
        Add("-i", from, "-map", "0:v");
        foreach (var (src, _, _) in tracks) Add("-map", $"0:a:{src}");
        Add("-map", "0:s?");
        if (mkv) Add("-map", "0:t?");
        Add("-c", "copy");
        for (int at = 0; at < tracks.Count; at++)
            if (tracks[at].made)
            {
                string title = NewTitle(m.Of("audio")[tracks[at].from], plan);
                Add($"-filter:a:{at}", Filter(s.Level), $"-c:a:{at}", "aac", $"-b:a:{at}", s.Kbps + "k", $"-metadata:s:a:{at}", "title=" + title);
                if (!mkv) Add($"-metadata:s:a:{at}", "handler_name=" + title);
                Add($"-disposition:a:{at}", tracks[at].mark ? "default" : "0");
            }
            // (only "default" is changed on the others: "commentary" and the like stay)
            else
            {
                var t = m.Of("audio")[tracks[at].from];
                if (plan.Kinds && t.KeptTitle != t.Title) Add($"-metadata:s:a:{at}", "title=" + t.KeptTitle);
                Add($"-disposition:a:{at}", tracks[at].mark ? "+default" : "-default");
            }
        if (plan.Kinds) foreach (var (t, i) in m.Of("subtitle").Select((t, i) => (t, i))) if (t.KeptTitle != t.Title) Add($"-metadata:s:s:{i}", "title=" + t.KeptTitle);
        // (MP4s can't really say it of subtitles)
        if (mkv) Add("-default_mode", "passthrough");
        if (mkv && plan.Subtitle is int sub)
            for (int i = 0; i < m.Of("subtitle").Count; i++) Add($"-disposition:s:{i}", i == sub ? "+default" : "-default");
        Add("-max_muxing_queue_size", "9999", "-strict", "-2");
        if (!mkv) Add("-movflags", "+faststart");
        Add("-f", mkv ? "matroska" : "mp4", to);
        a.AddRange(HashOnly);
        a.Add(hashes);
        return a;
    }

    static (List<string> video, List<string> audio) Hashes(string text)
    {
        // Up to ffmpeg 8: "0,v,MD5=<hash>". From 9: "#media_type 0: video" lines, then "0, <size>, <hash>".
        var lines = text.Split('\n').Select(x => x.Trim()).ToList();
        var kinds = new Dictionary<string, string>();
        foreach (var x in lines.Where(x => x.StartsWith("#media_type ")))
            if (x[12..].Split(':', 2) is [var n, var k]) kinds[n.Trim()] = k.Trim() switch { "video" => "v", "audio" => "a", var o => o };
        var l = lines.Where(x => !x.StartsWith('#')).Select(x => x.Split(',').Select(p => p.Trim()).ToArray()).Where(x => x.Length >= 3)   // (9 can add side data after: ", S=1, <size>, <hash>")
            .Select(x => x[1] is "v" or "a" ? (kind: x[1], hash: x[2].Replace("MD5=", "")) : (kind: kinds.GetValueOrDefault(x[0], ""), hash: x[2])).ToList();
        return (l.Where(x => x.kind == "v").Select(x => x.hash).ToList(), l.Where(x => x.kind == "a").Select(x => x.hash).ToList());
    }

    /// <summary>Null when the new file is the original and the new tracks; else what's wrong.</summary>
    public static string Compare(Media a, Media b, string hashA, string hashB, Plan plan, bool mkv = true)
    {
        if (mkv)
        {
            var was = a.Of("subtitle");
            if (!was.Select((t, i) => (t.Language, plan.Kinds ? t.KeptTitle : t.Title, t.Forced, plan.Subtitle is int sub ? i == sub : t.Default)).SequenceEqual(b.Of("subtitle").Select(t => (t.Language, t.Title, t.Forced, t.Default)))) return "the subtitles aren't marked as they should be";
        }
        foreach (var kind in new[] { "video", "subtitle", "attachment" })
            if (!a.Of(kind).Select(t => t.Codec).SequenceEqual(b.Of(kind).Select(t => t.Codec))) return $"the {kind} tracks aren't all there";
        var x = a.Of("audio");
        var y = b.Of("audio");
        var tracks = plan.Tracks;
        if (y.Count != tracks.Count) return "the sound tracks aren't all there";
        var made = Enumerable.Range(0, y.Count).Where(i => tracks[i].made).Select(i => (track: y[i], tracks[i].from)).ToList();
        if (made.Any(t => t.track.Codec != "aac" || t.track.Channels != 2 || t.track.Language != x[t.from].Language || !t.track.Title.Contains(Marker, StringComparison.OrdinalIgnoreCase))) return "a stereo track isn't right";
        // (the original ones, in the original's order)
        var places = Enumerable.Range(0, y.Count).Where(i => !tracks[i].made).OrderBy(i => tracks[i].from).ToList();
        var kept = places.Select(i => y[i]).ToList();
        if (!x.Select(t => (t.Codec, t.Channels, t.Language)).SequenceEqual(kept.Select(t => (t.Codec, t.Channels, t.Language)))) return "the original sound tracks have changed";
        // (where none is marked, an MP4 has to mark one)
        if (tracks.Any(t => t.mark) ? !tracks.Select(t => t.mark).SequenceEqual(y.Select(t => t.Default)) : made.Any(t => t.track.Default)) return "the wrong sound track would play first";
        var (va, aa) = Hashes(hashA);
        var (vb, ab) = Hashes(hashB);
        if (va.Count != a.Of("video").Count || aa.Count != x.Count || ab.Count != y.Count) return "it couldn't be compared with the original";
        if (!va.SequenceEqual(vb)) return "the picture isn't the same as the original's";
        if (!aa.SequenceEqual(places.Select(i => ab[i]))) return "the original sound isn't the same";
        if (a.Chapters != b.Chapters) return "the chapters aren't all there";
        if (a.Length <= 0 || Math.Abs(a.Length - b.Length) > 2) return $"it's {b.Length:0} seconds long, and the original says {a.Length:0}";
        foreach (var (t, from) in made)
            if (t.Length is double l && kept[from].Length is double k && Math.Abs(l - k) > 1.5) return $"a stereo track is {l:0.0} seconds long, and the sound it's from is {k:0.0}";
        for (int i = 0; i < a.Of("video").Count; i++)
            if (a.Of("video")[i].Dolby != b.Of("video")[i].Dolby || a.Of("video")[i].Transfer != b.Of("video")[i].Transfer) return "the picture's HDR details were lost";
        // the sound against the picture (the whole file may begin a few hundredths later)
        static double? Gap(Media m, Track t) => m.Of("video").FirstOrDefault(v => !v.Picture)?.Start is double v0 && t.Start is double t0 ? t0 - v0 : null;
        foreach (var (t, from) in made.Concat(kept.Select((t, i) => (t, i))))
            if (Gap(a, x[from]) is double before && Gap(b, t) is double after && Math.Abs(after - before) > 0.1) return "the sound would be out of step with the picture";
        return null;
    }

    // ------------------------------------------------------------ one file
    /// <summary>For the tests: where originals are kept, in place of the top of the film's drive.</summary>
    public static string KeptBase;

    /// <summary>The top of the drive a file is really on, where its original's kept.</summary>
    public static string DriveTop(string file) => Os.TopFor(file);

    static bool InKept(string file) => new[] { KeptFolder, OldKeptFolder }.Any(k => file.Contains(Path.DirectorySeparatorChar + k + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    static string KeptPath(string file)
    {
        string dir = Path.Combine(KeptBase ?? DriveTop(file), KeptFolder);
        try
        {
            // (if a library is the whole drive, Plex would take the kept originals for more films)
            if (!Directory.Exists(dir)) { Directory.CreateDirectory(dir); Os.SameAccess(Path.GetDirectoryName(dir), dir); }
            string ignore = Path.Combine(dir, ".plexignore");
            if (!File.Exists(ignore)) File.WriteAllText(ignore, "# Originals kept by StormKeeper: not for the library.\n*\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string p = Path.Combine(dir, $"{DateTime.Now:yyMMdd_HHmmss}_{Path.GetFileName(file)}");
        for (int n = 2; File.Exists(p); n++) p = Path.Combine(dir, $"{DateTime.Now:yyMMdd_HHmmss}_{n}_{Path.GetFileName(file)}");
        return p;
    }

    static (long size, long ticks) Stamp(string file) { var f = new FileInfo(file); return (f.Length, f.LastWriteTimeUtc.Ticks); }

    static void Note(string file, string title, string result, string why, string kept = null, DateTime? until = null, string was = null, string rule = null)
    {
        var (size, ticks) = Stamp(file);
        lock (gate)
        {
            Book.Files.TryGetValue(file, out var r);
            bool same = r != null && r.Size == size && r.Ticks == ticks;
            // (the file's been replaced by something else since its original was kept: that's left where it is, and said)
            if (r?.Kept != null && !same && r.Kept != kept && File.Exists(r.Kept))
            {
                var goes = r.KeepUntil ?? DateTime.Now.AddDays(7);
                (Book.Loose ??= new()).Add(new StereoLoose { Kept = r.Kept, Until = goes });
                Log.Write($"Stereo: {title} has changed since its original was kept, so that stays in {r.Kept} until {goes:d MMM}");
            }
            Book.Files[file] = new StereoRecord
            {
                Title = title, Result = result, Why = why, At = DateTime.Now, Size = size, Ticks = ticks, Tries = result == "failed" ? (same ? r.Tries : 0) + 1 : 0,
                Rule = rule, Kept = kept ?? (same ? r.Kept : null), KeepUntil = until ?? (same ? r.KeepUntil : null), Was = was ?? (same ? r.Was : null)
            };
        }
        Save();
    }

    /// <summary>True: it's worth looking at (not dealt with already, or changed since).</summary>
    public static bool Wanted(string file, string rule)
    {
        lock (gate)
        {
            if (!Book.Files.TryGetValue(file, out var r)) return true;
            try { if (Stamp(file) != (r.Size, r.Ticks)) return true; } catch (IOException) { return false; }
            return r.Result == "failed" && (r.Tries < 2 || r.Why == Locked) || r.Result is "skipped" or "done" && r.Rule != rule;
        }
    }

    /// <summary>The choices for one file. After the language was changed for new films only, one that was there before goes on
    /// with what it was then; one that's been dealt with, with what that was done by (the new file's date would make it a new
    /// film). A film counts as there from the latest of when Plex added it and its file's own dates.</summary>
    public static StereoSettings For(string file, StereoSettings s, DateTime added)
    {
        if (s.Earlier.Count == 0) return s;
        try
        {
            lock (gate) if (Book.Files.TryGetValue(file, out var r) && r.Rule != null && Stamp(file) == (r.Size, r.Ticks)) return s.In(StereoSettings.LanguageIn(r.Rule));
            var f = new FileInfo(file);
            var there = new[] { added, f.CreationTime, f.LastWriteTime }.Max();
            return s.Earlier.OrderBy(e => e.Until).FirstOrDefault(e => there < e.Until) is StereoEarlier was ? s.In(was.Language) : s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return s; }
    }

    /// <summary>Whether any film has been looked at yet: if so, a change of language has to say what becomes of those.</summary>
    public static bool Begun { get { lock (gate) return Book.Checked != null || Book.Files.Count > 0; } }

    const string Locked = "It's a read-only file.";

    /// <summary>Marked read-only: left alone until that's taken off. Looked at afresh each time, as taking it off changes
    /// neither the size nor the date.</summary>
    static bool IsLocked(string file) => Os.ReadOnly(file);

    static string NewName(string start, string end) => Store.PathOf($"{start}-{Guid.NewGuid():N}{end}");

    /// <summary>Makes the new file beside the original, checks it, then swaps them. True: done; false: it didn't need it.</summary>
    public static bool Do(string file, string title, StereoSettings s, string tools, int keepDays, Action<double, string> tell, CancellationToken ct, PlexApi plex = null)
    {
        if (!CanDo(file)) { Note(file, title, "skipped", $"{Ext(file)} files can't be done"); return false; }
        tell(0, null);
        var before = Stamp(file);
        var a = Probe(tools, file, ct);
        var (plan, whyNot) = Think(a, s);
        StereoRecord had;
        lock (gate) had = Book.Files.TryGetValue(file, out var h) && (h.Size, h.Ticks) == before ? h : null;
        if (whyNot != null)
        {
            // (one that's been done stays in the list as done)
            if (had?.Result == "done") { lock (gate) had.Rule = s.Rule; Save(); } else Note(file, title, "skipped", whyNot, rule: s.Rule);
            return false;
        }
        if (Os.WhyNotChange(file) is string no) throw new LaterException(no);
        if (IsLocked(file)) throw new LaterException(Locked);
        string target = TargetOf(file), dir = Path.GetDirectoryName(file);
        if (target != file && !s.Convert) { Note(file, title, "skipped", $"{Ext(file)} files have to become MKVs, and that's turned off", rule: s.Rule); return false; }
        if (target != file && File.Exists(target)) throw new BackupException($"It has to become an MKV, and there's already a {Path.GetFileName(target)} beside it.");
        Room(dir, before.size);

        string partial = file + Partial, hashes = NewName(HashFile, ".txt"), note = NewName(NowFile, ".json");
        // (done before, with its original still kept: that's the one to go on keeping, not the one in between)
        bool still = had?.Kept != null && File.Exists(had.Kept);
        string kept = keepDays > 0 && !still ? KeptPath(file) : null, old = kept ?? file + Old;
        if (kept != null && Os.WhyNotKeep(file, Path.GetDirectoryName(kept)) is string cant) throw new LaterException(cant);
        Directory.CreateDirectory(Env.Data);
        Store.SaveTo(note, new StereoNow { File = file, Target = target, Partial = partial, Old = old });
        bool tidy = true;
        try
        {
            void To(double share) => tell(Math.Clamp(share, 0, 1), null);
            void Line(string l, double from, double part) { if (l.StartsWith("out_time_us=") && long.TryParse(l[12..], out long us) && a.Length > 0) To(from + part * Math.Min(1, us / 1e6 / a.Length)); }
            string ffmpeg = Path.Combine(tools, Os.Program("ffmpeg"));
            var (code, _, error) = Run(ffmpeg, Arguments(file, partial, hashes, a, plan, s), ct, l => Line(l, 0, 0.75));
            if (code != 0) throw new BackupException("ffmpeg couldn't make it: " + error);
            string was = File.ReadAllText(hashes);
            To(0.75);
            var b = Probe(tools, partial, ct);
            (code, _, error) = Run(ffmpeg, Quietly.Concat(new[] { "-i", partial }).Concat(HashOnly).Append(hashes), ct, l => Line(l, 0.75, 0.25));
            if (code != 0) throw new BackupException("The new file couldn't be read back: " + error);
            if (Compare(a, b, was, File.ReadAllText(hashes), plan, Ext(target) == ".mkv") is string wrong) throw new BackupException("The new file wasn't used: " + wrong + ".");
            ct.ThrowIfCancellationRequested();
            // (onto the disk itself: until then a power cut could leave the film's name on half a file, and the original goes in time)
            try { Flush(partial); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new BackupException("The new file couldn't be put safely on the disk: " + e.Message); }
            ct.ThrowIfCancellationRequested();
            // (a scan that looked in the instant between the two names could think the film had gone)
            for (int i = 0; plex != null; i++)
            {
                // (a Plex that isn't answering may be starting again, and scans as it does: waited for, like a scan)
                string wait = "waiting for Plex to answer";
                try { if (!plex.Scanning(ct)) break; wait = "waiting for Plex to finish scanning"; }
                catch (NoPlexException) { }
                tell(1, wait);
                if (i == 400) throw new LaterException("Plex has been scanning, or not answering, all the while.");
                if (ct.WaitHandle.WaitOne(3000)) ct.ThrowIfCancellationRequested();
            }
            if (Stamp(file) != before) throw new LaterException("It changed while it was being worked on.");

            // From here it isn't cancelled: two renames on the same drive.
            Os.SameOrigin(file, partial);
            Swap(file, target, partial, old);
            // (the names too, before anything's written down or deleted)
            Os.SettleNames(Path.GetDirectoryName(target)); Os.SettleNames(Path.GetDirectoryName(old));
            Note(target, title, "done", plan.Makes ? "" : Languages.Name(s.Language) + " put first", still ? had.Kept : kept, still ? had.KeepUntil : kept == null ? null : DateTime.Now.AddDays(keepDays), still ? had.Was : target == file ? null : file, s.Rule);
            if (target != file) lock (gate) Book.Files.Remove(file);
            if (kept == null)
                try { File.Delete(old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { tidy = false; Log.Write($"Stereo: the original is still at {old}, and is deleted at the next start: {e.Message}"); }
            Log.Write($"{(plan.Makes ? "Stereo track added" : Languages.Name(s.Language) + " put first")}: {title}" + (target == file ? "" : " (it's an MKV now)") + (kept == null ? "" : $" (the original is kept until {DateTime.Now.AddDays(keepDays):d MMM})"));
            return true;
        }
        finally
        {
            try
            {
                if (File.Exists(partial)) File.Delete(partial);
                if (File.Exists(hashes)) File.Delete(hashes);
                if (tidy && (File.Exists(target) || File.Exists(file))) File.Delete(note);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Stereo: something's left to tidy at the next start: " + e.Message); }
        }
    }

    /// <summary>Waits until a file's all on the disk. (Changed only by the tests.)</summary>
    public static Action<string> Flush = Flushed;
    public static void Flushed(string file) { using var f = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); f.Flush(true); }

    /// <summary>The original goes to old, and the new file takes its name. Where the drive allows a file two names, the
    /// new one replaces it in a single step, so the film's never missing, even for an instant (Plex may look at any time).
    /// Else it's two renames, one straight after the other.</summary>
    static void Swap(string file, string target, string partial, string old)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(old));
        if (target == file && old.EndsWith(Old))
            try { File.Move(partial, file, true); return; }      // (the original isn't being kept)
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new LaterException("It's in use: " + e.Message); }
        if (target == file && Os.HardLink(old, file))
            try { File.Move(partial, file, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { File.Delete(old); throw new LaterException("It's in use: " + e.Message); }
        try { File.Move(file, old); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new LaterException("It's in use: " + e.Message); }
        try { File.Move(partial, target); }
        catch { File.Move(old, file); throw; }
    }

    /// <summary>Space for the copy, and a twentieth of the drive always left free.</summary>
    static void Room(string dir, long size)
    {
        var (free, total) = Files.Space(dir);
        if (total > 0 && free - size < total / 20) throw new FullException($"{Os.DriveOf(dir)} is nearly full ({Text.Size(free)} free), so no more are done until there's room. Originals being kept go by themselves in time.");
    }

    /// <summary>At the start: one that was cut short. The original goes back if it was moved and nothing took its place.</summary>
    public static void ClearUp()
    {
        if (!Directory.Exists(Env.Data)) return;
        foreach (var note in Directory.GetFiles(Env.Data, NowFile + "*.json")) ClearUp(note);
        foreach (var f in Directory.GetFiles(Env.Data, HashFile + "*.txt")) try { File.Delete(f); } catch (IOException) { }
    }

    static void ClearUp(string note)
    {
        try
        {
            var n = Store.Read<StereoNow>(note);
            if (!File.Exists(n.Target) && !File.Exists(n.File) && File.Exists(n.Old)) { File.Move(n.Old, n.File); Log.Write("Stereo: it was cut short part way, so the original was put back: " + n.File); }
            if (!File.Exists(n.Target) && !File.Exists(n.File)) { Log.Write($"Stereo: {n.File} isn't there (is its drive attached?), so nothing was tidied"); return; }
            // (both names were on the original, and the new file hadn't replaced it yet)
            if (File.Exists(n.Partial) && File.Exists(n.Target) && File.Exists(n.Old) && Stamp(n.Old) == Stamp(n.Target)) File.Delete(n.Old);
            if (File.Exists(n.Partial)) File.Delete(n.Partial);
            if (File.Exists(n.Target) && File.Exists(n.Old))
            {
                if (n.Old.EndsWith(Old)) File.Delete(n.Old);
                // (swapped, but cut short before it was written down)
                else if (!Records().Any(r => r.r.Kept == n.Old)) Note(n.Target, Path.GetFileNameWithoutExtension(n.Target), "done", "", n.Old, DateTime.Now.AddDays(7), n.Target == n.File ? null : n.File);
            }
            File.Delete(note);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Write("Stereo: couldn't tidy up after the last time: " + e.Message); }
    }

    /// <summary>How much longer an original is kept when its film is no longer where it was (renamed, replaced by a
    /// better copy, or deleted). After that it goes too, or it would stay for ever.</summary>
    public const int LastDays = 30;

    static bool There(string folder) { try { return Directory.Exists(folder); } catch (Exception) { return false; } }

    /// <summary>Kept originals whose time is up: where the new file is still there, at once; where it's gone, LastDays
    /// later. Never while the drive either is on isn't attached.</summary>
    public static int DeleteOld(DateTime now)
    {
        int n = 0;
        bool changed = false;
        foreach (var (file, r) in Records().Where(x => x.r.Kept != null && x.r.KeepUntil < now))
            try
            {
                if (!File.Exists(file))
                {
                    if (r.KeepUntil.Value.AddDays(LastDays) > now || !There(Path.GetPathRoot(file)) || !There(Path.GetDirectoryName(r.Kept))) continue;
                    if (File.Exists(r.Kept)) Log.Write($"Stereo: {r.Title} is no longer at {file}, and it's {LastDays} days past its original's time, so the original goes: {r.Kept}");
                }
                if (File.Exists(r.Kept)) { File.Delete(r.Kept); n++; }
                lock (gate) { r.Kept = null; r.KeepUntil = null; }
                changed = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Stereo: couldn't delete {r.Kept}: {e.Message}"); }
        List<StereoLoose> loose;
        lock (gate) loose = (Book.Loose ??= new()).Where(l => l.Until < now).ToList();
        foreach (var l in loose)
            try
            {
                if (!There(Path.GetDirectoryName(l.Kept))) continue;       // (its drive isn't attached)
                if (File.Exists(l.Kept)) { File.Delete(l.Kept); n++; }
                lock (gate) Book.Loose.Remove(l);
                changed = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Stereo: couldn't delete {l.Kept}: {e.Message}"); }
        if (changed) Save();
        if (n > 0) Log.Write($"Stereo: {n} kept original{(n == 1 ? "" : "s")} deleted, as {(n == 1 ? "its" : "their")} time was up");
        return n;
    }

    /// <summary>The originals being kept now: how many, and how much room they take.</summary>
    public static (int count, long bytes) KeptNow()
    {
        List<string> all;
        lock (gate) all = Book.Files.Values.Where(r => r.Kept != null).Select(r => r.Kept).Concat((Book.Loose ??= new()).Select(l => l.Kept)).Distinct(Os.NameOrder).ToList();
        int count = 0;
        long bytes = 0;
        foreach (var f in all)
            try { var i = new FileInfo(f); if (i.Exists) { count++; bytes += i.Length; } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (count, bytes);
    }

    /// <summary>Those left as they were get their two tries again. How many.</summary>
    public static int RetryFailed()
    {
        int n = 0;
        lock (gate) foreach (var r in Book.Files.Values.Where(r => r.Result == "failed" && r.Tries > 0)) { r.Tries = 0; n++; }
        if (n > 0) { Save(); Log.Write($"Stereo: {n} that {(n == 1 ? "was left as it was" : "were left as they were")} will be tried again"); }
        return n;
    }

    public static void PutBack(string file)
    {
        StereoRecord r;
        lock (gate) if (!Book.Files.TryGetValue(file, out r) || r.Kept == null) throw new BackupException("Its original isn't kept any more.");
        if (!File.Exists(r.Kept)) throw new BackupException("The original isn't there: " + r.Kept);
        if (File.Exists(file) && Stamp(file) != (r.Size, r.Ticks)) throw new BackupException("That file has been changed or replaced since the stereo track was added, so it's been left alone. The original is in " + r.Kept);
        string to = r.Was ?? file, aside = file + Partial, note = NewName(NowFile, ".json");
        if (to != file && File.Exists(to)) throw new BackupException("There's another file where the original was: " + to);
        Store.SaveTo(note, new StereoNow { File = to, Target = to, Partial = aside, Old = r.Kept });
        try { if (File.Exists(file)) File.Move(file, aside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { File.Delete(note); throw new BackupException("It's in use: " + e.Message); }
        try { File.Move(r.Kept, to); }
        catch { if (File.Exists(aside)) File.Move(aside, file); File.Delete(note); throw; }
        lock (gate) Book.Files.Remove(file);
        Note(to, r.Title, "back", "You put the original back");
        Log.Write("Original put back: " + r.Title);
        if (File.Exists(aside)) File.Delete(aside);
        File.Delete(note);
    }

    // ------------------------------------------------------------ the library
    public static List<(string key, string title)> Libraries(CancellationToken ct)
    {
        using var plex = new PlexApi();
        return plex.Sections(ct).Where(x => x.type is "movie" or "show").Select(x => (x.key, x.title)).ToList();
    }

    /// <summary>The last time the library was looked through: how many would have been done but for where they are, and the first and why.</summary>
    public static (int count, string first) Barred { get; private set; }

    /// <summary>Just one, that somebody asked for. Why nothing was done, or "".</summary>
    public static string One(string file, string title, StereoSettings s, Progress p, CancellationToken ct)
    {
        string tools = FindTools(s.FFmpeg) ?? throw new BackupException("ffmpeg isn't found. Choose its folder on the Stereo Sound page.");
        PlexApi plex = null;
        try
        {
            // (it works without Plex too, but if it's there it's asked)
            try { plex = new PlexApi(); if (plex.Playing(ct).Contains(file)) throw new LaterException("It's being watched. Try again when that's finished."); }
            catch (LaterException) { throw; }
            catch (BackupException) { plex?.Dispose(); plex = null; }
            p.Plain = true;
            p.Start(title, 1000);
            if (Do(file, title, s, tools, OneDays(s), (share, doing) => { p.Set((long)(share * 1000)); p.Stage = title + (doing == null ? "" : $" ({doing})"); }, ct, plex)) return "";
        }
        finally { plex?.Dispose(); p.Plain = false; }
        return Records().First(r => r.file.Equals(file, Os.Names)).r.Why;
    }
    /// <summary>How long its original's kept: a week at least, to try it out.</summary>
    public static int OneDays(StereoSettings s) => Math.Max(7, s.KeepDays);

    /// <summary>The files that need something, going by what Plex knows of their tracks, that haven't been dealt with.</summary>
    public static List<StereoItem> Find(StereoSettings s, PlexApi plex, Progress p, CancellationToken ct)
    {
        var found = new List<StereoItem>();
        var seen = new HashSet<string>(Os.NameOrder);
        var locked = new List<string>();
        var barred = new List<string>();
        static IEnumerable<JsonElement> In(JsonElement e, string name) => e.TryGetProperty(name, out var all) && all.ValueKind == JsonValueKind.Array ? all.EnumerateArray() : Enumerable.Empty<JsonElement>();
        static DateTime Added(JsonElement m) => long.TryParse(PlexApi.Get(m, "addedAt"), out long t) && t is > 0 and < 100_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime : default;
        bool Worth(string f, DateTime added) => f.Length > 0 && !InKept(f) && CanDo(f) && (s.Convert || TargetOf(f) == f) && !seen.Contains(f) && Wanted(f, For(f, s, added).Rule);
        foreach (var (key, type, title) in plex.Sections(ct).Where(x => x.type is "movie" or "show" && s.Does(x.key)))
        {
            p.Start($"Looking through {title}…");
            var ids = plex.All($"/library/sections/{key}/all?type={(type == "movie" ? 1 : 4)}", ct)
                .Where(m => In(m, "Media").SelectMany(v => In(v, "Part")).Any(x => Worth(PlexApi.Get(x, "file"), Added(m)))).Select(m => PlexApi.Get(m, "ratingKey")).ToList();
            p.Plain = true;
            p.Start($"Looking through {title}…", ids.Count);
            foreach (var some in ids.Chunk(PlexApi.Chunk))
            {
                foreach (var m in plex.All("/library/metadata/" + string.Join(",", some), ct))
                {
                    string name = PlexApi.Get(m, "title");
                    if (type == "show") name = $"{PlexApi.Get(m, "grandparentTitle")} S{PlexApi.Get(m, "parentIndex").PadLeft(2, '0')}E{PlexApi.Get(m, "index").PadLeft(2, '0')} {name}";
                    else if (PlexApi.Get(m, "year") is { Length: > 0 } y) name += $" ({y})";
                    foreach (var part in In(m, "Media").SelectMany(v => In(v, "Part")))
                    {
                        string f = PlexApi.Get(part, "file");
                        if (!Worth(f, Added(m))) continue;
                        var with = For(f, s, Added(m));
                        var tracks = In(part, "Stream").Where(x => PlexApi.Get(x, "streamType") == "2").Select(x => new Track
                        {
                            Kind = "audio", Title = PlexApi.Get(x, "title"), Language = PlexApi.Get(x, "languageTag") is { Length: > 0 } l ? l : PlexApi.Get(x, "languageCode"),
                            Channels = int.TryParse(PlexApi.Get(x, "channels"), out int c) ? c : 0, Default = PlexApi.Get(x, "default") is "True" or "true" or "1",
                            Comment = PlexApi.Get(x, "title").Contains("commentary", StringComparison.OrdinalIgnoreCase)
                        }).ToList();
                        // (one Plex hasn't looked into yet is left until it has)
                        if (tracks.Count == 0) continue;
                        var (plan, _) = Think(new Media { Tracks = tracks.Prepend(new Track { Kind = "video" }).ToList() }, with);
                        if (plan == null || !seen.Add(f)) continue;
                        if (Os.WhyNotChange(f) is string no) barred.Add($"{name}: {no}"); else if (IsLocked(f)) locked.Add(name); else found.Add(new(f, name, key, plan.Makes, with.Language));
                    }
                }
                p.Add(some.Length);
            }
            p.Plain = false;
        }
        if (locked.Count > 0) Log.Write($"Stereo: {locked.Count:N0} left alone, as {(locked.Count == 1 ? "it's a read-only file" : "they're read-only files")} ({Os.ReadOnlyHelp}): {string.Join(", ", locked.Take(5))}{(locked.Count > 5 ? "…" : "")}");
        if (barred.Count > 0) Log.Write($"Stereo: {barred.Count:N0} left alone because of where they are: {string.Join(" ", barred.Take(5))}{(barred.Count > 5 ? " …" : "")}");
        Barred = (barred.Count, barred.FirstOrDefault());
        lock (gate) { Book.Left = found.Count; Book.Checked = DateTime.Now; }
        Save();
        return found;
    }

    /// <summary>As many as there's time for. until() is asked between files: true stops it there.</summary>
    // the run going on now, for the Jobs page
    static object liveGate;
    static List<StereoItem> liveItems;
    static SortedDictionary<int, (string title, double share, string doing)> liveNow;
    static Dictionary<int, DateTime> liveSince;
    static Func<(int taken, int ended)> liveAt;

    /// <summary>What's being done now (each file, how far, since when) and the next ones, or null when nothing is.</summary>
    public static (List<(string title, string file, double share, string doing, DateTime since)> now, List<(string title, string file)> next, int count, int taken, int ended)? Live(int show = 100)
    {
        var g = liveGate;
        if (g == null) return null;
        lock (g)
        {
            if (liveItems == null) return null;
            var (taken, ended) = liveAt();
            return (liveNow.Select(x => (x.Value.title, liveItems[x.Key].File, x.Value.share, x.Value.doing, liveSince[x.Key])).ToList(),
                liveItems.Skip(taken).Take(show).Select(i => (i.Title, i.File)).ToList(), liveItems.Count, taken, ended);
        }
    }

    public static (int done, int failed, int left, string note) RunAll(StereoSettings s, Func<bool> until, Progress p, CancellationToken ct)
    {
        string tools = FindTools(s.FFmpeg) ?? throw new BackupException("ffmpeg isn't found. Choose its folder on the Stereo Sound page.");
        DeleteOld(DateTime.Now);
        using var plex = new PlexApi();
        var items = Find(s, plex, p, ct);
        int done = 0, failed = 0, at = 0, inARow = 0, ended = 0;
        string note = null;
        bool stop = false;
        var one = new object();
        var now = new SortedDictionary<int, (string title, double share, string doing)>();
        var since = new Dictionary<int, DateTime>();
        lock (one) { liveItems = items; liveNow = now; liveSince = since; liveAt = () => (at, ended); liveGate = one; }
        p.Start("", items.Count * 1000L);
        p.Plain = true;
        void Show()
        {
            lock (one)
            {
                p.Set((long)((ended + now.Values.Sum(x => x.share)) * 1000));
                p.Stage = $"{ended:N0} of {items.Count:N0} looked at. Now: " + string.Join(", ", now.Values.Select(x => $"{x.title} ({x.doing ?? $"{x.share:0%}"})"));
            }
        }
        void Work()
        {
            while (true)
            {
                int n;
                lock (one)
                {
                    if (stop || ct.IsCancellationRequested || at == items.Count) return;
                    if (until()) { stop = true; return; }
                    n = at++;
                    now[n] = (items[n].Title, 0, null);
                    since[n] = DateTime.Now;
                }
                Show();
                var i = items[n];
                try
                {
                    if (!File.Exists(i.File)) continue;
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(i.File) < TimeSpan.FromMinutes(30)) continue;      // (still arriving, perhaps)
                    HashSet<string> watched;
                    for (var until = DateTime.Now + PlexWait; ; )
                        try { watched = plex.Playing(ct); break; }
                        catch (NoPlexException) when (DateTime.Now < until)
                        {
                            lock (one) now[n] = (i.Title, 0, "waiting for Plex to answer");
                            Show();
                            if (ct.WaitHandle.WaitOne(PlexAsk)) ct.ThrowIfCancellationRequested();
                        }
                    if (watched.Contains(i.File)) { Log.Write($"Stereo: {i.Title} is being watched, so it's left for now"); continue; }
                    bool did = Do(i.File, i.Title, s.In(i.Language), tools, s.KeepDays, (share, doing) => { lock (one) now[n] = (i.Title, share, doing); Show(); }, ct, plex);
                    lock (one) { if (did) done++; inARow = 0; }
                    lock (gate) Book.Left = Math.Max(0, Book.Left - 1);
                    if (did) plex.Look(i.Section, Path.GetDirectoryName(i.File), ct);
                }
                catch (OperationCanceledException) { return; }
                catch (FullException e) { lock (one) { note ??= e.Message; stop = true; } }
                // (no fault of the film's: it isn't counted against it, and is done another night)
                catch (NoPlexException e) { lock (one) { note ??= "It stopped there, and goes on next time. " + e.Message; stop = true; } }
                catch (LaterException e) { Log.Write($"Stereo: {i.Title} is left for now. {e.Message}"); }
                catch (Exception e)
                {
                    Log.Write($"Stereo: {i.Title} was left as it was. {(e is BackupException ? e.Message : e)}");
                    try { if (File.Exists(i.File)) Note(i.File, i.Title, "failed", e.Message, rule: s.In(i.Language).Rule); } catch (IOException) { }
                    lock (one) { failed++; if (++inARow == 5) { note ??= "Five in a row didn't work, so it stopped. The Activity tab says why."; stop = true; } }
                }
                finally { lock (one) { now.Remove(n); since.Remove(n); ended++; } Show(); }
            }
        }
        try
        {
            var workers = Enumerable.Range(0, Math.Clamp(s.AtOnce, 1, 8)).Select(_ => Task.Factory.StartNew(Work, TaskCreationOptions.LongRunning)).ToArray();
            Task.WaitAll(workers);
        }
        finally { p.Plain = false; lock (one) { liveItems = null; liveGate = null; } }
        ct.ThrowIfCancellationRequested();
        Save();
        return (done, failed, Counts().left, note);
    }
}

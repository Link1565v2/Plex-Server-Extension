using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlexBackupApp;

public enum Kind { Full, Database, Playlists }
public enum Repeat { Off, Daily, Weekly, Monthly }

/// <summary>Where things are. The PLEXBACKUP_* variables point a test copy at stand-ins, never at the real Plex.</summary>
public static class Env
{
    static string V(string name) => Environment.GetEnvironmentVariable("PLEXBACKUP_" + name) is { Length: > 0 } s ? s : null;

    // (the app was called Plex Backup until 1.6.0 and Plex Server Extension until 1.13.0, and its settings stay where they were)
    public static string Data = V("DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Plex Backup");
    public static string PlexData = V("PLEX_DATA");
    public static string PlexExe = V("PLEX_EXE");
    public static string PlexSqlite = V("PLEX_SQLITE");
    public static string Matching = V("MATCHING");
    public static string Theme = V("THEME");             // "dark" or "light", whatever Windows is on
    public static string Language = V("LANGUAGE");       // in place of the computer's own
    public static string PlexUrl = V("PLEX_URL") ?? "http://127.0.0.1:32400";
    public static string PlexKey = V("PLEX_KEY") ?? @"Software\Plex, Inc.\Plex Media Server";      // (under HKCU)
    public static string StormAmpKey = V("STORMAMP_KEY") ?? @"Software\StormAmp";                   // (under HKCU)
    public static string StormAmpFolder = V("STORMAMP_FOLDER");                                     // "none": not installed
    public static string StormAmpKeeper = V("STORMAMP_KEEPER") ?? "StormAmpPlexKeeper";            // (a mutex its tray icon holds, in its own session)
    // (a test copy never rewrites the real one's Start With Windows entry)
    public static string RunValue = V("RUN_VALUE") ?? (V("DATA") == null ? "StormKeeper" : "StormKeeper Test");
    public static bool IsTest => V("DATA") != null;

    // ---- updates (only ever changed for a test copy)
    static string T(string name) => IsTest ? V(name) : null;
    public static string UpdateFeed = T("UPDATE_FEED"), UpdateKey = T("UPDATE_KEY");             // a stand-in list of releases, and the key it's signed with
    static TimeSpan Seconds(string name, double minutes) => double.TryParse(T(name), out double s) ? TimeSpan.FromSeconds(s) : TimeSpan.FromMinutes(minutes);
    public static TimeSpan UpdateWait = Seconds("UPDATE_WAIT", 2);                               // before the first look
    public static TimeSpan UpdateQuiet = Seconds("UPDATE_QUIET", 15);                            // how long nothing has to have run, for Automatic
    public static bool NoIcon = T("ICON") == "none";                                             // no icon in the tray, so no notifications
}

/// <summary>When a job runs. Monthly is the first such weekday of the month (the first Tuesday, say).</summary>
public class Schedule
{
    public Repeat Repeat { get; set; } = Repeat.Off;
    public DayOfWeek Day { get; set; } = DayOfWeek.Sunday;
    public int Minutes { get; set; } = 5 * 60;          // after midnight

    /// <summary>The first time it's due after this moment, or null when it's off.</summary>
    public DateTime? Next(DateTime after)
    {
        if (Repeat == Repeat.Off) return null;
        for (var d = after.Date; ; d = d.AddDays(1))
        {
            var at = d.AddMinutes(Minutes);
            if (at <= after) continue;
            if (Repeat == Repeat.Daily) return at;
            if (d.DayOfWeek == Day && (Repeat == Repeat.Weekly || d.Day <= 7)) return at;
        }
    }

    public bool Same(Schedule o) => o != null && Repeat == o.Repeat && Day == o.Day && Minutes == o.Minutes;

    public override string ToString()
    {
        string t = DateTime.Today.AddMinutes(Minutes).ToString("h:mm tt");
        return Repeat switch
        {
            Repeat.Daily => $"Every day at {t}",
            Repeat.Weekly => $"Every {Day} at {t}",
            Repeat.Monthly => $"First {Day} of the month at {t}",
            _ => "Not scheduled"
        };
    }
}

public class Settings
{
    public string Folder { get; set; } = "";
    public Schedule Full { get; set; } = new() { Repeat = Repeat.Monthly, Day = DayOfWeek.Tuesday, Minutes = 300 };
    public Schedule Database { get; set; } = new() { Repeat = Repeat.Weekly, Day = DayOfWeek.Sunday, Minutes = 300 };
    public Schedule Playlists { get; set; } = new() { Repeat = Repeat.Daily, Minutes = 240 };
    public int KeepFull { get; set; } = 4;
    public int KeepDatabase { get; set; } = 8;
    public int KeepPlaylists { get; set; } = 30;
    public bool StopPlex { get; set; }                   // (off: the databases are copied live, safely)
    public bool IncludeDated { get; set; } = true;       // Plex's own dated database copies, in a full backup
    public bool IncludeCache { get; set; } = true;
    public bool IncludeLogs { get; set; } = true;
    public bool CleanAccess { get; set; }                // old backups made externally count, and go, like its own
    public bool KeepPlex { get; set; }                   // Keep Plex Running
    public bool NotifySuccess { get; set; } = true;

    public string PlaylistFolder { get; set; } = "";     // empty: with the others
    public bool PlaylistCsv { get; set; } = true;
    public bool PlaylistM3u { get; set; } = true;
    public Dictionary<string, bool> PlaylistPicks { get; set; } = new();     // by Plex's number for it: in or out
    public bool PlaylistNew { get; set; } = true;        // those not in PlaylistPicks (none picked yet, or made since)

    public bool Wants(string playlist) => PlaylistPicks.TryGetValue(playlist, out bool yes) ? yes : PlaylistNew;

    /// <summary>Where a kind's backups go, then anywhere else they've gone: playlist ones made before they had a folder of
    /// their own are still listed, and count towards the number kept.</summary>
    public string[] Folders(Kind k) => k != Kind.Playlists || string.IsNullOrWhiteSpace(PlaylistFolder) || Files.Same(PlaylistFolder, Folder) ? new[] { Folder } : new[] { PlaylistFolder, Folder };

    [JsonIgnore] public bool Ready => !string.IsNullOrWhiteSpace(Folder);

    public StereoSettings Stereo { get; set; } = new();

    /// <summary>With none saved yet, it's a new install: the sound's language is the computer's. One that has settings, but
    /// from before there was a choice of language, goes on with English.</summary>
    public static Settings Load()
    {
        bool had = File.Exists(Store.PathOf("settings.json"));
        var s = Store.Load<Settings>("settings.json");
        if (!had) s.Stereo.Language = Languages.Default;
        return s;
    }

    public Schedule For(Kind k) => k switch { Kind.Full => Full, Kind.Database => Database, _ => Playlists };
    public int Keep(Kind k) => k switch { Kind.Full => KeepFull, Kind.Database => KeepDatabase, _ => KeepPlaylists };
    public Settings Copy() => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this));
}

/// <summary>How a job last went, and from when its schedule counts.</summary>
public class JobState
{
    public DateTime Since { get; set; }                  // scheduled runs due before this have been dealt with
    public DateTime? LastRun { get; set; }
    public DateTime? LastGood { get; set; }
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public int Tries { get; set; }                       // failed scheduled tries in a row
    public DateTime? RetryAt { get; set; }
}

public class State
{
    public JobState Full { get; set; } = new();
    public JobState Database { get; set; } = new();
    public JobState Playlists { get; set; } = new();
    public JobState For(Kind k) => k switch { Kind.Full => Full, Kind.Database => Database, _ => Playlists };
}

public static class Store
{
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static readonly object Gate = new();

    public static string PathOf(string name) => Path.Combine(Env.Data, name);

    public static T Load<T>(string name) where T : class, new()
    {
        string p = PathOf(name);
        if (!File.Exists(p)) return new T();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Opt) ?? new T(); }
        catch (Exception e)
        {
            // (damaged: kept aside rather than written over)
            try { File.Copy(p, p + ".damaged", true); } catch { }
            Log.Write($"{name} couldn't be read ({e.Message}): starting with the defaults, the old one is kept as {name}.damaged");
            return new T();
        }
    }

    public static void Save<T>(string name, T value) => SaveTo(PathOf(name), value);

    public static void SaveTo<T>(string path, T value)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // (onto the disk itself before it takes the old one's place, or a power cut could leave a blank file)
            using (var f = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Opt)));
                f.Flush(true);
            }
            File.Move(path + ".tmp", path, true);
        }
    }

    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Opt);
}

public static class Log
{
    static readonly object Gate = new();
    public static event Action<string> Added;
    public static string File_ => Store.PathOf("activity.log");

    public static void Write(string text)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Env.Data);
                var f = new FileInfo(File_);
                if (f.Exists && f.Length > 2_000_000) File.Move(File_, File_ + ".1", true);
                File.AppendAllText(File_, line + Environment.NewLine);
            }
            catch { }       // (a log that can't be written never stops a backup)
        }
        Added?.Invoke(line);
    }

    public static string Tail(int bytes = 60_000)
    {
        try
        {
            using var s = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            s.Seek(-Math.Min(bytes, s.Length), SeekOrigin.End);
            return new StreamReader(s).ReadToEnd();
        }
        catch { return ""; }
    }
}

/// <summary>What's happening now, read by the window every so often.</summary>
public class Progress
{
    public volatile string Stage = "";
    public volatile bool Counting;       // files, rather than bytes
    public volatile bool Plain;          // only the bar, no amounts
    long done, total;
    public long Done => Interlocked.Read(ref done);
    public long Total => Interlocked.Read(ref total);
    public void Add(long n) => Interlocked.Add(ref done, n);
    public void Set(long n) => Interlocked.Exchange(ref done, n);
    public void Start(string stage, long totalBytes = 0, bool files = false)
    {
        Counting = files;
        Interlocked.Exchange(ref done, 0);
        Interlocked.Exchange(ref total, totalBytes);
        Stage = stage;
    }
}

/// <summary>Something went wrong in a way worth saying in plain words.</summary>
public class BackupException(string message) : Exception(message);
/// <summary>There was nothing to do: said, but it isn't a failure and isn't tried again.</summary>
public class NothingException(string message) : BackupException(message);
/// <summary>Plex Media Server didn't answer, or refused: no fault of whatever was being worked on.</summary>
public class NoPlexException(string message) : BackupException(message);

public static class Text
{
    public static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0} MB" : $"{b / 1024.0:0} KB";
    public static string Name(Kind k) => k switch { Kind.Full => "Full backup", Kind.Database => "Database backup", _ => "Playlist backup" };
    public static string When(DateTime? d) => d == null ? "Never" : d.Value.Date == DateTime.Today ? $"Today {d:h:mm tt}" : $"{d:ddd d MMM yyyy, h:mm tt}";
}

using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PlexBackupApp;

/// <summary>The Plex Media Server whose folders are shared with this container, or that's installed on this machine: as src/Plex.cs is for Windows. Its settings
/// are in Preferences.xml, and whether it's running is asked over the network.</summary>
public static class Plex
{
    // Where the official container and LinuxServer's have it, then others', then one installed without a container.
    static readonly string[] Places =
    {
        "/config/Library/Application Support/Plex Media Server", "/config/Plex Media Server",
        "/var/lib/plexmediaserver/Library/Application Support/Plex Media Server"
    };

    public static readonly string DatabasesPart = Path.Combine("Plug-in Support", "Databases");
    public const string LibraryDb = "com.plexapp.plugins.library.db", PreferencesFile = "Preferences.xml", PreferencesToo = "Preferences.json";
    public static string DataFolder => Env.PlexData ?? Places.FirstOrDefault(p => File.Exists(Path.Combine(p, DatabasesPart, LibraryDb))) ?? Places[0];
    public static bool IsLibrary(string file) => Path.GetFileName(file).StartsWith("com.plexapp.plugins.library.", StringComparison.OrdinalIgnoreCase);
    public static string Databases => Path.Combine(DataFolder, DatabasesPart);
    public static bool Found => File.Exists(Path.Combine(Databases, LibraryDb));

    /// <summary>One of Plex's settings, or null when it hasn't that one. Newer Plexes keep them in a second file too.</summary>
    static string Preference(string name)
    {
        for (int go = 1; ; go++)
        {
            try
            {
                string xml = Path.Combine(DataFolder, PreferencesFile), json = Path.Combine(DataFolder, PreferencesToo);
                if (File.Exists(xml)) return XDocument.Load(xml).Root?.Attribute(name)?.Value;
                if (!File.Exists(json)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(json));
                return doc.RootElement.TryGetProperty(name, out var v) ? v.ToString() : null;
            }
            catch (UnauthorizedAccessException) { throw new BackupException(NotMine); }
            // (Plex may be writing it this moment)
            catch (Exception e) when (e is IOException or XmlException or JsonException)
            {
                if (go == 3) throw new BackupException("Plex's settings file couldn't be read: " + e.Message);
                Thread.Sleep(300);
            }
        }
    }

    static string NotMine => "StormKeeper isn't allowed to read Plex's files. " + (Os.InContainer
        ? "Set PUID and PGID to the user and group Plex runs as, and start StormKeeper again." : "Run its installer again, so that it runs as the user Plex does.");

    public static string Token => Preference("PlexOnlineToken");

    /// <summary>What answers at Plex's address: its identity, "" when it's busy (updating its databases, say), or null when nothing does.</summary>
    public static string Identity(string address = null)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using var res = http.Send(new HttpRequestMessage(HttpMethod.Get, (address ?? Env.PlexUrl).TrimEnd('/') + "/identity"));
            if (!res.IsSuccessStatusCode) return (int)res.StatusCode == 503 ? "" : null;
            using var doc = JsonDocument.Parse(res.Content.ReadAsStream());
            return doc.RootElement.GetProperty("MediaContainer").GetProperty("machineIdentifier").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or UriFormatException or NotSupportedException or IOException) { return null; }
    }

    public static bool IsRunning => Identity() != null;

    /// <summary>Why it can't be backed up as things are, or null. Besides the library being there: that it's the one the
    /// Plex that answers is using. After Plex's container is made again (or its data folder is moved), this one can be
    /// left looking at the old folder, and would go on backing that up without a word.</summary>
    public static string WhyNot
    {
        get
        {
            try { Directory.GetFiles(DataFolder); }
            catch (UnauthorizedAccessException) { return NotMine; }
            catch (IOException) { }
            if (!Found) return $"Plex's library database isn't in {Databases}. " + (Os.InContainer ? "Is Plex's folder shared with StormKeeper's container?" : "If Plex keeps it somewhere else, run StormKeeper's installer again.");
            string mine = null, running = Identity();
            try { mine = Preference("ProcessedMachineIdentifier"); }
            catch (BackupException e) { if (e.Message == NotMine) return NotMine; }     // (otherwise the check below does alone)
            string db = Path.Combine(Databases, LibraryDb);
            bool handed = Mounts.HandedOn(db);
            const string Handed = "Plex keeps its data in a folder of Windows' or a Mac's, and from in here StormKeeper can't tell whether Plex is using its database, so a copy might not be sound. Keep Plex's /config in a Docker volume instead.";
            // (its -shm or -wal beside it: it's in use, or wasn't closed properly)
            if (string.IsNullOrEmpty(running)) return handed && (File.Exists(db + "-shm") || File.Exists(db + "-wal")) && !DbCheck.InUse(db) ? Handed : null;
            string old = Os.InContainer ? "Set StormKeeper's container up again so it sees Plex's folder as it is now." : "Run StormKeeper's installer again so it looks in the right folder.";
            if (!string.IsNullOrEmpty(mine) && mine != running) return $"The Plex that's running isn't the one whose folder StormKeeper can see. {old}";
            // (a few tries: it may be just starting)
            for (int i = 0; i < 5; i++)
            {
                if (DbCheck.InUse(db)) return null;
                Thread.Sleep(1000);
            }
            return Identity() == null ? null : handed ? Handed : $"Plex is running, but it isn't using the library database StormKeeper can see. {old}";
        }
    }

    /// <summary>What a backup keeps of Plex besides its databases or data folder. It holds Plex's sign-in, so only its owner can read it.</summary>
    public static void SaveSettings(string backup)
    {
        int saved = 0;
        foreach (string name in new[] { PreferencesFile, PreferencesToo })
        {
            string from = Path.Combine(DataFolder, name), to = Path.Combine(backup, name);
            if (!File.Exists(from)) continue;
            try { File.Copy(from, to, true); saved++; }
            // (some shares have no permissions to copy with it: it's there, and that's what matters)
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(to) && new FileInfo(to).Length == new FileInfo(from).Length) saved++;
                else throw new BackupException("Plex's settings couldn't be saved: " + e.Message);
            }
        }
        if (saved == 0) throw new BackupException($"Plex's settings couldn't be saved: {PreferencesFile} isn't there.");
    }

    public static string CheckDatabase(string file, CancellationToken ct) => DbCheck.Fault(file, ct);

    // ---- not on Linux yet: restoring, and stopping and starting Plex
    const string NotYet = "The Linux version can't do that yet.";
    public static void Stop() => throw new BackupException(NotYet);
    public static void Start() => throw new BackupException(NotYet);
    public static void ExportRegistry(string file) => throw new BackupException(NotYet);
    public static void ImportRegistry(string file) => throw new BackupException(NotYet);
}

public static class PlexStopped
{
    public static void Begin() { }
    public static void End() { }
    public static void Resume() { }
}

public static class KeepPlexPause
{
    public static void Begin() { }
    public static void End() { }
}

/// <summary>Another StormAmp's playlist backups can't be told of from inside a container, so playlists are always done here.</summary>
public static class StormAmp { public static string Folder => null; }

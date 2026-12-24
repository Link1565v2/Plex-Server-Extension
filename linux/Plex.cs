using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PlexBackupApp;

/// <summary>The Plex Media Server whose folders are shared with this container: as src/Plex.cs is for Windows. Its settings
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
    public const string LibraryDb = "com.plexapp.plugins.library.db", PreferencesFile = "Preferences.xml";
    public static string DataFolder => Env.PlexData ?? Places.FirstOrDefault(p => File.Exists(Path.Combine(p, DatabasesPart, LibraryDb))) ?? Places[0];
    public static bool IsLibrary(string file) => Path.GetFileName(file).StartsWith("com.plexapp.plugins.library.", StringComparison.OrdinalIgnoreCase);
    public static string Databases => Path.Combine(DataFolder, DatabasesPart);
    public static bool Found => File.Exists(Path.Combine(Databases, LibraryDb));

    static string Preference(string name)
    {
        try { return XDocument.Load(Path.Combine(DataFolder, PreferencesFile)).Root?.Attribute(name)?.Value; }
        catch (UnauthorizedAccessException) { throw new BackupException(NotMine); }
        catch (Exception e) when (e is IOException or XmlException) { return null; }
    }

    const string NotMine = "StormKeeper isn't allowed to read Plex's files. Set PUID and PGID to the user and group Plex runs as, and start StormKeeper again.";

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
    /// Plex that answers is using. After Plex's container is made again, this one can be left looking at the old one's
    /// folder, and would go on backing that up without a word.</summary>
    public static string WhyNot
    {
        get
        {
            try { Directory.GetFiles(DataFolder); }
            catch (UnauthorizedAccessException) { return NotMine; }
            catch (IOException) { }
            if (!Found) return $"Plex's library database isn't in {Databases}. Is Plex's folder shared with StormKeeper's container?";
            string mine, running;
            try { mine = Preference("ProcessedMachineIdentifier"); } catch (BackupException e) { return e.Message; }
            running = Identity();
            if (string.IsNullOrEmpty(running)) return null;
            const string old = "Set StormKeeper's container up again so it sees Plex's folder as it is now.";
            if (!string.IsNullOrEmpty(mine) && mine != running) return $"The Plex that's running isn't the one whose folder StormKeeper can see. {old}";
            // (a few tries: it may be just starting)
            for (int i = 0; i < 5; i++)
            {
                if (DbCheck.InUse(Path.Combine(Databases, LibraryDb))) return null;
                Thread.Sleep(1000);
            }
            return Identity() == null ? null : $"Plex is running, but it isn't using the library database StormKeeper can see. {old}";
        }
    }

    /// <summary>What a backup keeps of Plex besides its databases or data folder. It holds Plex's sign-in, so only its owner can read it.</summary>
    public static void SaveSettings(string backup)
    {
        string to = Path.Combine(backup, PreferencesFile);
        try
        {
            File.Copy(Path.Combine(DataFolder, PreferencesFile), to, true);
            File.SetUnixFileMode(to, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        // (some shares have no such permissions to set)
        catch (Exception) when (File.Exists(to) && new FileInfo(to).Length > 0) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new BackupException("Plex's settings couldn't be saved: " + e.Message); }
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

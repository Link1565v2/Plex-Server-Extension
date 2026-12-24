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

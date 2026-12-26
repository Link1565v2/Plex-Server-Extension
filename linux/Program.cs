namespace PlexBackupApp;

static class Program
{
    public static readonly string Version = typeof(Program).Assembly.GetName().Version.ToString(3);

    static int Main(string[] args)
    {
        string V(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } s ? s : otherwise;
        Env.Data = V("STORMKEEPER_DATA", Os.InContainer ? "/stormkeeper" : "/var/lib/stormkeeper");
        Env.PlexData = V("PLEX_DATA", null);
        int port = int.TryParse(V("STORMKEEPER_PORT", ""), out int n) ? n : 8770;
        string plexUrl = V("PLEX_URL", Os.InContainer ? "http://host.docker.internal:32400" : "http://127.0.0.1:32400");
        switch (args.FirstOrDefault())
        {
            case null: return Web.Run(port, plexUrl);
            case "setup": return SetupHelper.Run(port);
            case "check": return SetupHelper.Check(plexUrl);
            case "try" when args.Length == 2: return Try(args[1], plexUrl);
            case "version": return Works();
            case "health":
                try { using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) }; return http.Send(new(HttpMethod.Get, $"http://127.0.0.1:{port}/health")).IsSuccessStatusCode ? 0 : 1; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return 1; }
            case "reset-password":
                File.Delete(Store.PathOf(SignIn.FileName));
                Console.WriteLine("The password is gone. " + (Os.InContainer ? "Restart StormKeeper's container, then look in its log for the code to choose a new one." : "Restart StormKeeper to get a code for choosing a new one."));
                return 0;
            default: Console.WriteLine("StormKeeper " + Version + "\n  (nothing)       run it\n  setup           the setup page, which needs Docker's socket\n  try <folder>    whether Plex can be read and backups can go in a folder\n  version         its version, and whether it can run here\n  reset-password  choose a new password"); return 2;
        }
    }

    /// <summary>For the installer, as the user StormKeeper will run as: a line for each thing, and 1 when it couldn't make backups.</summary>
    static int Try(string folder, string plexUrl)
    {
        Env.PlexUrl = plexUrl;
        string plex = Plex.WhyNot, backups = BackupJob.WhyNotFolder(folder);
        Console.WriteLine(plex ?? "Plex's library can be read.");
        Console.WriteLine(backups ?? "Backups can be written." + (Files.Space(folder) is { total: > 0 } s ? $" {Text.Size(s.free)} free." : ""));
        Console.WriteLine(Plex.IsRunning ? "Plex answers." : $"Plex didn't answer at {plexUrl}. Only playlist backups need that, and the address can be changed in Settings.");
        return plex == null && backups == null ? 0 : 1;
    }

    /// <summary>Uses what this has to find on the machine (OpenSSL, and what SQLite was built for), so the installer knows before it changes anything.</summary>
    static int Works()
    {
        try
        {
            System.Security.Cryptography.SHA256.HashData("x"u8);
            DbCheck.Ask(":memory:", "SELECT 1;");
            Console.WriteLine(Version);
            return 0;
        }
        catch (Exception e) { Console.WriteLine((e.InnerException ?? e).Message); return 1; }
    }
}

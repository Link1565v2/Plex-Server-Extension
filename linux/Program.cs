namespace PlexBackupApp;

static class Program
{
    public static readonly string Version = typeof(Program).Assembly.GetName().Version.ToString(3);

    static int Main(string[] args)
    {
        string V(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } s ? s : otherwise;
        Env.Data = V("STORMKEEPER_DATA", "/stormkeeper");
        Env.PlexData = V("PLEX_DATA", null);
        int port = int.TryParse(V("STORMKEEPER_PORT", ""), out int n) ? n : 8770;
        switch (args.FirstOrDefault())
        {
            case null: return Web.Run(port, V("PLEX_URL", "http://host.docker.internal:32400"));
            case "setup": return SetupHelper.Run(port);
            case "check": return SetupHelper.Check(V("PLEX_URL", "http://host.docker.internal:32400"));
            case "health":
                try { using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) }; return http.Send(new(HttpMethod.Get, $"http://127.0.0.1:{port}/health")).IsSuccessStatusCode ? 0 : 1; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return 1; }
            case "reset-password":
                File.Delete(Store.PathOf(SignIn.FileName));
                Console.WriteLine("The password is gone. Restart StormKeeper's container, then look in its log for the code to choose a new one.");
                return 0;
            default: Console.WriteLine("StormKeeper " + Version + "\n  (nothing)       run it\n  setup           the setup page, which needs Docker's socket\n  reset-password  choose a new password"); return 2;
        }
    }
}

using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlexBackupApp;

/// <summary>StormKeeper's page, and what it asks for.</summary>
public static class Web
{
    /// <summary>What belongs to this StormKeeper rather than to the backups.</summary>
    public class Server { public string PlexUrl { get; set; } public List<string> Media { get; set; } }
    const string ServerFile = "server.json";

    /// <summary>What Settings shows and saves. The rest of the shared Settings (stopping Plex) isn't on Linux yet, so it can't be set; Stereo Sound's are on its own tab.</summary>
    public record Prefs(string Folder, string PlaylistFolder, Schedule Full, Schedule Database, Schedule Playlists, int KeepFull, int KeepDatabase, int KeepPlaylists,
        bool IncludeDated, bool IncludeCache, bool IncludeLogs, bool PlaylistCsv, bool PlaylistM3u, bool PlaylistNew, Dictionary<string, bool> PlaylistPicks, string PlexUrl, bool Anyway = false);
    record Pass(string Code, string Password, string Old);
    record Which(string Name);
    record Address(string Url);
    public record At(string Path);

    /// <summary>The page says some things one way in a container and another way installed: &lt;!--docker-->…&lt;!--installed-->…&lt;!--end-->.</summary>
    static string Words(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<!--docker-->(.*?)<!--installed-->(.*?)<!--end-->", m => m.Groups[Os.InContainer ? 1 : 2].Value, System.Text.RegularExpressions.RegexOptions.Singleline);

    /// <summary>The folders inside one, for Browse.</summary>
    /// <param name="root">Where the machine's own folders are: "" when they're just there.</param>
    public static IResult Folders(string root, At at)
    {
        string path = Path.GetFullPath("/" + (at.Path ?? "").Trim('/'));
        var d = new DirectoryInfo(root + path);
        if (!d.Exists) return No("That folder isn't there, or StormKeeper isn't allowed to look in it.");
        // (in a container a link leads somewhere in there, not on the machine, so links aren't followed)
        var skip = FileAttributes.Hidden | (root == "" ? 0 : FileAttributes.ReparsePoint);
        string[] system = root == "" ? new[] { "proc", "sys", "dev", "boot", "tmp" } : new[] { "proc", "sys", "dev", "run", "boot", "tmp" };
        var inside = d.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = skip, IgnoreInaccessible = true })
            .Select(x => x.Name).Where(n => path != "/" || !system.Contains(n)).Order(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
        var space = Files.Space(d.FullName);
        return Results.Ok(new { path, inside, free = space.total > 0 ? Text.Size(space.free) + " free" : "" });
    }

    /// <summary>The one address to answer on (127.0.0.1: only this machine), or null for all. In a container that's for Docker to say.</summary>
    public static IPAddress Only => !Os.InContainer && IPAddress.TryParse(Environment.GetEnvironmentVariable("STORMKEEPER_LISTEN"), out var a) ? a : null;

    /// <summary>The page's files, the same safe headers on every answer, and nothing from other sites taken for the page's own.</summary>
    public static WebApplication Make(int port, SignIn door, string page)
    {
        // (it would otherwise watch every folder under the one it was started in for changes to its settings files, which it
        // hasn't any of. That's /: the whole machine)
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, Args = new[] { "--hostBuilder:reloadConfigOnChange=false" } });
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => { if (Only is IPAddress one) k.Listen(one, port); else k.ListenAnyIP(port); k.Limits.MaxRequestBodySize = 256 << 10; k.AddServerHeader = false; });
        b.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(3));
        var app = b.Build();
        app.Use(async (c, next) =>
        {
            var h = c.Response.Headers;
            h.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            h.XContentTypeOptions = "nosniff"; h["Referrer-Policy"] = "no-referrer"; h.CacheControl = "no-store";
            string path = c.Request.Path;
            if (path.StartsWith("/api/"))
            {
                // (only the page's own script can add this: another site's would have to ask first, and is never told yes)
                if (c.Request.Method != "GET" && c.Request.Headers["X-StormKeeper"] != "1") { c.Response.StatusCode = 403; return; }
                if (path is not ("/api/door" or "/api/first" or "/api/enter") && !door.Has(c.Request.Cookies[door.Cookie])) { c.Response.StatusCode = 401; return; }
            }
            try { await next(); }
            catch (Exception e) when (!c.Response.HasStarted && e is BackupException or IOException or UnauthorizedAccessException)
            {
                c.Response.StatusCode = 400;
                await c.Response.WriteAsJsonAsync(new { error = e.Message });
            }
        });
        foreach (var (at, name, type) in new[] { ("/", page + ".html", "text/html"), ("/" + page + ".js", page + ".js", "text/javascript"), ("/common.js", "common.js", "text/javascript"), ("/stereo.js", "stereo.js", "text/javascript"), ("/style.css", "style.css", "text/css"), ("/mark.svg", "mark.svg", "image/svg+xml") })
        {
            using var s = typeof(Web).Assembly.GetManifestResourceStream("web/" + name);
            var m = new MemoryStream(); s.CopyTo(m); var bytes = m.ToArray();
            if (type == "text/html") bytes = System.Text.Encoding.UTF8.GetBytes(Words(System.Text.Encoding.UTF8.GetString(bytes)));
            app.MapGet(at, () => Results.Bytes(bytes, type + (type[0] == 't' ? "; charset=utf-8" : "")));
        }
        app.MapGet("/health", () => "ok");
        app.MapGet("/api/door", (HttpContext c) => new { chosen = door.Chosen, inside = door.Has(c.Request.Cookies[door.Cookie]), version = Program.Version });
        app.MapPost("/api/first", (HttpContext c, Pass p) => { string no = door.First(Who(c), p.Code, p.Password, out var t); return In(door, c, no, t); });
        app.MapPost("/api/enter", (HttpContext c, Pass p) => { string no = door.Enter(Who(c), p.Password, out var t); return In(door, c, no, t); });
        app.MapPost("/api/leave", (HttpContext c) => { door.Leave(c.Request.Cookies[door.Cookie]); c.Response.Cookies.Delete(door.Cookie); });
        return app;
    }

    static IPAddress Who(HttpContext c) => c.Connection.RemoteIpAddress ?? IPAddress.None;

    static IResult In(SignIn door, HttpContext c, string no, string token)
    {
        if (no != null) return No(no);
        c.Response.Cookies.Append(door.Cookie, token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = c.Request.IsHttps, MaxAge = TimeSpan.FromDays(30), Path = "/" });
        return Results.Ok(new { });
    }

    public static IResult No(string error) => Results.Json(new { error }, statusCode: 400);

    public static void SayCode(string code, string what, int port)
    {
        string at = Os.InContainer ? "http://<this server's address>:<the port you gave it>" : $"http://{Only?.ToString() ?? "<this server's address>"}:{port}";
        Console.WriteLine($"\n  ------------------------------------------------------------\n  {what}\n  Open {at} and enter the code:  {code}\n  ------------------------------------------------------------\n");
    }

    static string CleanUrl(string url)
    {
        url = (url ?? "").Trim().TrimEnd('/');
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.PathAndQuery == "/" && u.UserInfo == "" ? url : throw new BackupException("Plex's address should look like http://192.168.1.10:32400.");
    }

    public static int Run(int port, string plexUrl)
    {
        Log.Added += Console.WriteLine;
        try { Directory.CreateDirectory(Env.Data); File.WriteAllText(Store.PathOf(".can-write"), ""); File.Delete(Store.PathOf(".can-write")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"StormKeeper can't write to its own folder, {Env.Data}: {e.Message}"); return 1; }
        var server = Store.Load<Server>(ServerFile);
        Env.PlexUrl = server.PlexUrl ?? plexUrl;
        var door = new SignIn(true);
        var runner = new Runner();
        (string title, string text, bool good, DateTime at)? last = null;
        runner.Told += (title, text, good) => last = (title, text, good, DateTime.Now);

        // Whether Plex can be backed up is looked at now and then, not for every look at the page.
        string why = null; bool running = false; DateTime looked = DateTime.MinValue; int looking = 0;
        void Look()
        {
            if (Interlocked.Exchange(ref looking, 1) == 1) return;
            Task.Run(() =>
            {
                try { why = Plex.WhyNot; running = Plex.IsRunning; }
                catch (Exception e) { why = e.Message; }
                finally { looked = DateTime.Now; looking = 0; }
            });
        }

        var app = Make(port, door, "app");
        app.MapPost("/api/password", (HttpContext c, Pass p) => { string no = door.Change(Who(c), p.Old, p.Password, out var t); return In(door, c, no, t); });

        app.MapGet("/api/status", () =>
        {
            if (DateTime.Now - looked > TimeSpan.FromSeconds(20)) Look();
            var s = runner.Settings;
            var p = runner.Progress;
            string amounts = p.Total <= 0 || p.Plain ? "" : p.Counting ? $"{p.Done:N0} of {p.Total:N0}" : $"{Text.Size(p.Done)} of {Text.Size(p.Total)}";
            return new
            {
                version = Program.Version, ready = s.Ready, now = $"{DateTime.Now:ddd d MMM, h:mm tt}", zone = TimeZoneInfo.Local.Id,
                plex = new { looked = looked != DateTime.MinValue, problem = why, running, folder = Plex.DataFolder },
                busy = runner.Busy, stage = p.Stage, amounts, part = p.Total > 0 ? Math.Clamp(p.Done / (double)p.Total, 0, 1) : (double?)null,
                canCancel = runner.CanCancel, cancelling = runner.Cancelling,
                last = last is var (title, text, good, at) ? new { title, text, good, at = Text.When(at) } : null,
                jobs = Enum.GetValues<Kind>().Select(k =>
                {
                    var j = runner.State.For(k); var next = runner.Next(k);
                    return new { kind = k, ran = j.LastRun != null, lastRun = Text.When(j.LastRun), j.Ok, j.Message, next = next == null ? "Not scheduled" : next <= DateTime.Now ? "Soon" : Text.When(next) };
                })
            };
        });
        app.MapPost("/api/run/{kind}", (Kind kind) => !runner.Settings.Ready ? No("Choose a backup folder in Settings first.") : runner.Start(kind, false) ? Results.Ok(new { }) : No("Something is running already."));
        app.MapPost("/api/cancel", () => runner.Cancel());

        app.MapGet("/api/backups", () =>
        {
            var s = runner.Settings;
            var space = s.Ready ? Files.Space(s.Folder) : default;
            return new
            {
                free = space.total > 0 ? $"{Text.Size(space.free)} free of {Text.Size(space.total)}" : "", folder = s.Folder,
                all = Backups.List(s).Select(b => new { name = Path.GetFileName(b.Path), b.Kind, when = Text.When(b.When), size = b.Info == null ? "" : Text.Size(b.Info.Bytes), b.Status, good = b.Info is { Warnings.Count: 0 }, notes = b.Info == null ? new() : b.Info.Warnings.Concat(b.Info.Notes).ToList() })
            };
        });
        app.MapPost("/api/delete", (Which w) =>
        {
            // (only one that's in the list: a name is never made into a path)
            var b = Backups.List(runner.Settings).FirstOrDefault(b => Path.GetFileName(b.Path) == w.Name);
            return b == null ? No("That backup isn't there any more.") : runner.Delete(b) ? Results.Ok(new { }) : No("Something is running already.");
        });

        app.MapGet("/api/settings", () =>
        {
            var s = runner.Settings;
            return new
            {
                prefs = new Prefs(s.Folder, s.PlaylistFolder, s.Full, s.Database, s.Playlists, s.KeepFull, s.KeepDatabase, s.KeepPlaylists, s.IncludeDated, s.IncludeCache, s.IncludeLogs, s.PlaylistCsv, s.PlaylistM3u, s.PlaylistNew, s.PlaylistPicks, Env.PlexUrl),
                folders = Mounts.ForBackups(), browse = !Os.InContainer
            };
        });
        // (in a container there'd only be its own folders to look at)
        if (!Os.InContainer) app.MapPost("/api/folders", (At at) => Folders("", at));
        app.MapPost("/api/settings", (Prefs n) =>
        {
            var s = runner.Settings.Copy();
            foreach (var plan in new[] { n.Full, n.Database, n.Playlists })
                if (plan == null || plan.Minutes is < 0 or >= 1440 || !Enum.IsDefined(plan.Repeat) || !Enum.IsDefined(plan.Day)) throw new BackupException("One of the schedules isn't right.");
            if (new[] { n.KeepFull, n.KeepDatabase, n.KeepPlaylists }.Any(k => k is < 1 or > 999)) throw new BackupException("Keep between 1 and 999 backups.");
            string url = CleanUrl(n.PlexUrl), folder = (n.Folder ?? "").Trim(), lists = (n.PlaylistFolder ?? "").Trim();
            if (lists != "" && Files.Same(lists, folder)) lists = "";
            var folders = lists == "" ? new[] { folder } : new[] { folder, lists };
            if (n.Anyway) Marker.Forget();
            foreach (var f in folders)
                if (BackupJob.WhyNotFolder(f) is string no) return Results.Json(new { error = no + (Os.InContainer || !no.StartsWith("That folder can't be written to") ? "" : $" To let StormKeeper use it, run this on the server: sudo stormkeeper folder '{f.Replace("'", "'\\''")}'"), anyway = Path.IsPathFullyQualified(f) && Marker.WhyNot(f) == no }, statusCode: 400);
            s.Folder = folder; s.PlaylistFolder = lists;
            s.Full = n.Full; s.Database = n.Database; s.Playlists = n.Playlists;
            s.KeepFull = n.KeepFull; s.KeepDatabase = n.KeepDatabase; s.KeepPlaylists = n.KeepPlaylists;
            s.IncludeDated = n.IncludeDated; s.IncludeCache = n.IncludeCache; s.IncludeLogs = n.IncludeLogs;
            s.PlaylistCsv = n.PlaylistCsv; s.PlaylistM3u = n.PlaylistM3u; s.PlaylistNew = n.PlaylistNew; s.PlaylistPicks = n.PlaylistPicks ?? new();
            Marker.Put(folders);
            server.PlexUrl = Env.PlexUrl = url;
            Store.Save(ServerFile, server);
            runner.SaveSettings(s);
            looked = DateTime.MinValue;
            return Results.Ok(new { });
        });
        app.MapPost("/api/try-plex", (Address a) =>
        {
            string id = Plex.Identity(CleanUrl(a.Url));
            return id == null ? No("Plex didn't answer there.") : Results.Ok(new { text = id == "" ? "Plex is there, but busy for the moment." : "Plex answered." });
        });
        app.MapGet("/api/playlists", (CancellationToken ct) =>
        {
            using var api = new PlexApi();
            return api.All("/playlists", ct).Select(l => new { id = PlexApi.Get(l, "ratingKey"), title = PlexApi.Get(l, "title") }).ToList();
        });
        StereoWeb.Map(app, runner, server, () => Store.Save(ServerFile, server));
        app.MapGet("/api/log", () => new { text = Log.Tail() });

        Log.Write($"StormKeeper {Program.Version} started");
        if (Os.InContainer && Mounts.Of(Env.Data)?.Top == "/") Log.Write($"Warning: {Env.Data} isn't shared or kept in a volume, so the settings and password are lost when this container is made again.");
        if (!door.Chosen) SayCode(door.Code, "Welcome to StormKeeper. It needs a password before it can be used.", port);
        runner.ClearUp();
        Look();
        using var clock = new Timer(_ => { try { runner.Tick(DateTime.Now); } catch (Exception e) { Log.Write("The schedule: " + e.Message); } }, null, 10_000, 10_000);
        // (Docker gives ten seconds, and the installed service twenty: a backup part way is cancelled and cleared, and what can't be in time is at the next start)
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            clock.Change(Timeout.Infinite, Timeout.Infinite);
            if (!runner.Close()) runner.Cancel();
            for (int i = 0; i < 70 && runner.Busy != null; i++) Thread.Sleep(100);
            Log.Write("StormKeeper stopped");
        });
        app.Run();
        return 0;
    }
}

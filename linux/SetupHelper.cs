using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PlexBackupApp;

/// <summary>The setup page. A running container can't give itself folders, so this one, with Docker's socket, finds Plex's
/// container, tries the folders in a container just like the one to be made, makes that, and goes. Plex's own container is
/// only looked at. Whoever would rather not share the socket gets the same as a Compose file.</summary>
public static class SetupHelper
{
    const string Label = "stormkeeper.made-by-setup";
    static string V(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } s ? s : otherwise;
    // (its container's name, and the address it listens on: 127.0.0.1 for only this machine, behind a reverse proxy say)
    static readonly string Name = V("STORMKEEPER_NAME", "stormkeeper"), Listen = V("STORMKEEPER_LISTEN", ""), Kept = Name + "-data", Before = Name + "-before";
    const string HostRoot = "/host";                    // the machine's own folders, for Browse, when they're shared too

    public record Plan(string Plex, string Backups, int Port, string PlexUrl, string Zone);
    public record Found(string Id, string Name, string Image, bool Running, bool Network, List<string> Folders);
    record At(string Path);

    // ------------------------------------------------------------ the trial run, inside a container like the one to be made
    public class Report { public string Plex { get; set; } public string Backups { get; set; } public string Address { get; set; } public string Folder { get; set; } public string Free { get; set; } }

    /// <summary>`check`: says as JSON what StormKeeper would find here. Null is good.</summary>
    public static int Check(string url)
    {
        Env.PlexUrl = url;
        var r = new Report { Folder = Plex.DataFolder, Plex = Plex.WhyNot, Backups = BackupJob.WhyNotFolder("/backups"), Address = Plex.IsRunning ? null : $"Plex didn't answer at {url}." };
        if (Files.Space("/backups") is { total: > 0 } s) r.Free = Text.Size(s.free);
        Console.WriteLine("REPORT " + JsonSerializer.Serialize(r));
        return 0;
    }

    // ------------------------------------------------------------ Plex's container
    static bool LooksLikePlex(string image, string name) =>
        Regex.IsMatch(image, @"(^|/)(pms-docker|plex|arch-plex(pass)?|plexmediaserver|docker-plex)(:|@|$)", RegexOptions.IgnoreCase) || Regex.IsMatch(name, @"^plex([-_ ]?(media)?[-_ ]?server)?$", RegexOptions.IgnoreCase);

    static string S(JsonNode n) => n?.GetValue<string>() ?? "";

    public static List<Found> FindPlex(Docker docker)
    {
        var all = new List<Found>();
        foreach (var c in docker.All())
        {
            string name = S(c["Names"]?.AsArray().FirstOrDefault()).TrimStart('/'), image = S(c["Image"]);
            if (!LooksLikePlex(image, name)) continue;
            all.Add(new Found(S(c["Id"]), name, image, S(c["State"]) == "running", S(c["HostConfig"]?["NetworkMode"]) == "host",
                c["Mounts"]?.AsArray().Select(m => $"{(S(m["Type"]) == "volume" ? "volume " + S(m["Name"]) : S(m["Source"]))} → {S(m["Destination"])}").ToList() ?? new()));
        }
        return all.OrderByDescending(f => f.Running).ToList();
    }

    /// <summary>Docker's own temporary name for a volume nobody named: Plex's library in one doesn't outlive its container.</summary>
    static bool Unnamed(JsonNode plex) => plex["Mounts"].AsArray().Any(m => S(m["Destination"]) == "/config" && S(m["Type"]) == "volume" && Regex.IsMatch(S(m["Name"]), "^[0-9a-f]{64}$"));

    /// <summary>Where Plex answers, as StormKeeper's container would reach it, and the network of Plex's it has to join for that, or null.</summary>
    static (string url, string join) Reach(Docker docker, JsonNode plex)
    {
        const string host = "http://host.docker.internal:";
        if (S(plex["HostConfig"]?["NetworkMode"]) == "host") return (host + "32400", null);
        if (plex["HostConfig"]?["PortBindings"]?["32400/tcp"] is JsonArray { Count: > 0 } p && S(p[0]["HostPort"]) is { Length: > 0 } port && S(p[0]["HostIp"]) is "" or "0.0.0.0" or "::") return (host + port, null);
        foreach (var n in plex["NetworkSettings"]?["Networks"]?.AsObject() ?? new JsonObject())
        {
            // (on a network somebody made, containers find each other by name. Not one that gives each its own place on the
            // real network: joining that takes an address there, and it can be reached without)
            if (n.Key is not ("bridge" or "host" or "none") && S(docker.Network(n.Key)?["Driver"]) == "bridge") return ($"http://{S(plex["Name"]).TrimStart('/')}:32400", n.Key);
            if (S(n.Value?["IPAddress"]) is { Length: > 0 } ip) return ($"http://{ip}:32400", null);
        }
        return (host + "32400", null);
    }

    static string Join(Docker docker, Plan p) => docker.Look(p.Plex) is JsonNode plex && Reach(docker, plex) is var (url, join) && url == p.PlexUrl ? join : null;

    /// <summary>The image this helper is running from, which StormKeeper's container uses too.</summary>
    static string Image(Docker docker)
    {
        string id = null;
        try { id = Regex.Match(File.ReadAllText("/proc/self/mountinfo"), "/containers/([0-9a-f]{64})/").Groups[1].Value; } catch (IOException) { }
        var me = docker.Look(string.IsNullOrEmpty(id) ? Environment.MachineName : id) ?? throw new BackupException("This container couldn't be found through Docker's socket.");
        return S(me["Config"]["Image"]);
    }

    // ------------------------------------------------------------ StormKeeper's container
    static void Right(Plan p)
    {
        if (string.IsNullOrWhiteSpace(p.Plex) || !Regex.IsMatch(p.Plex, "^[a-zA-Z0-9][a-zA-Z0-9_.-]+$")) throw new BackupException("Choose Plex's container.");
        if (string.IsNullOrWhiteSpace(p.Backups) || !p.Backups.StartsWith('/') || p.Backups.Any(char.IsControl) || p.Backups.Split('/').Contains("..") || p.Backups.TrimEnd('/') == "") throw new BackupException("Choose a folder for the backups, with its full path.");
        if (p.Port is < 1 or > 65535) throw new BackupException("The port has to be between 1 and 65535.");
        if (!Uri.TryCreate(p.PlexUrl, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.PathAndQuery != "/") throw new BackupException("Plex's address should look like http://192.168.1.10:32400.");
        if (!Regex.IsMatch(p.Zone ?? "", @"^[A-Za-z0-9_+\-/]{1,64}$")) throw new BackupException("That time zone isn't right.");
    }

    static JsonObject Container(Plan p, string image, bool trial)
    {
        var mounts = new JsonArray
        {
            // (one that isn't there is an error, rather than a new empty folder made by Docker)
            new JsonObject { ["Type"] = "bind", ["Source"] = p.Backups, ["Target"] = "/backups" }
        };
        if (!trial) mounts.Add(new JsonObject { ["Type"] = "volume", ["Source"] = Kept, ["Target"] = "/stormkeeper" });
        var c = new JsonObject
        {
            ["Image"] = image, ["Env"] = new JsonArray("TZ=" + p.Zone, "PLEX_URL=" + p.PlexUrl), ["Labels"] = new JsonObject { [Label] = trial ? "trial" : "1" },
            ["HostConfig"] = new JsonObject { ["VolumesFrom"] = new JsonArray(p.Plex + ":ro"), ["Mounts"] = mounts, ["ExtraHosts"] = new JsonArray("host.docker.internal:host-gateway") }
        };
        var h = c["HostConfig"];
        if (trial) { c["Cmd"] = new JsonArray("check"); c["Tty"] = true; }
        else
        {
            c["ExposedPorts"] = new JsonObject { ["8770/tcp"] = new JsonObject() };
            h["PortBindings"] = new JsonObject { ["8770/tcp"] = new JsonArray(new JsonObject { ["HostIp"] = Listen, ["HostPort"] = p.Port.ToString() }) };
            h["RestartPolicy"] = new JsonObject { ["Name"] = "unless-stopped" };
        }
        return c;
    }

    public static Report Try(Docker docker, Plan p)
    {
        Right(p);
        string id = docker.Create($"{Name}-trial-{Guid.NewGuid().ToString("N")[..8]}", Container(p, Image(docker), true));
        try
        {
            if (Join(docker, p) is string net) docker.Connect(net, id);
            docker.Start(id);
            docker.Wait(id);
            string said = docker.Said(id);
            var m = Regex.Match(said, @"REPORT (\{.*\})");
            return m.Success ? JsonSerializer.Deserialize<Report>(m.Groups[1].Value) : throw new BackupException("The trial run ended early: " + said.Trim());
        }
        finally { docker.Remove(id); }
    }

    /// <summary>Makes it, in place of one this helper made before: that one goes back if the new one doesn't start.</summary>
    public static void Make(Docker docker, Plan p)
    {
        Right(p);
        string image = Image(docker);
        var old = docker.Look(Name);
        if (old != null && S(old["Config"]?["Labels"]?[Label]) != "1") throw new BackupException($"There's already a container called {Name} that this setup didn't make, so it's left alone. Remove or rename it first, or use the Compose file.");
        if (docker.Look(Before) is JsonNode left)
        {
            // (from a setup cut short: with no other, it's the only one there is)
            if (old == null) throw new BackupException($"There's a container called {Before}, from a setup that was cut short. Rename it to {Name}, then try again.");
            if (S(left["Config"]?["Labels"]?[Label]) != "1") throw new BackupException($"There's a container called {Before} that this setup didn't make. Rename it first.");
            docker.Remove(Before);
        }
        bool ran = old?["State"]?["Running"]?.GetValue<bool>() == true;
        if (old != null) { if (ran) docker.Stop(Name); docker.Rename(Name, Before); }
        try
        {
            string id = docker.Create(Name, Container(p, image, false));
            if (Join(docker, p) is string net) docker.Connect(net, id);
            docker.Start(id);
            Thread.Sleep(4000);
            if (docker.Look(id)?["State"] is not JsonNode now || now["Running"]?.GetValue<bool>() != true || now["Restarting"]?.GetValue<bool>() == true) throw new BackupException("StormKeeper's container didn't stay up.");
        }
        catch
        {
            if (docker.Look(Name) != null) docker.Remove(Name);
            if (old != null) { docker.Rename(Before, Name); if (ran) docker.Start(Name); }
            throw;
        }
        if (old != null) docker.Remove(Before);
    }

    static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "$$") + "\"";

    public static string Compose(Plan p, string image, string join)
    {
        Right(p);
        string mine = join == null ? "" : $"\n    # (Plex's own network too, to reach it by name)\n    networks:\n      default:\n      plex:";
        string networks = join == null ? "" : $"\nnetworks:\n  plex:\n    external: true\n    name: {Q(join)}";
        return $"""
            services:
              stormkeeper:
                image: {Q(image)}
                container_name: {Name}
                restart: unless-stopped
                environment:
                  TZ: {Q(p.Zone)}
                  PLEX_URL: {Q(p.PlexUrl)}
                ports:
                  - {Q((Listen == "" ? "" : Listen + ":") + p.Port + ":8770")}
                extra_hosts:
                  - "host.docker.internal:host-gateway"{mine}
                # Plex's own folders, at the same places, to read only
                volumes_from:
                  - {Q($"container:{p.Plex}:ro")}
                volumes:
                  - {Kept}:/stormkeeper
                  - type: bind
                    source: {Q(p.Backups)}
                    target: /backups
                    bind:
                      create_host_path: false
            volumes:
              {Kept}:
                name: {Kept}{networks}

            """;
    }

    // ------------------------------------------------------------ the page
    public static int Run(int port)
    {
        using var docker = new Docker();
        try { docker.All(); }
        catch (BackupException e) { Console.WriteLine(e.Message); return 1; }
        var door = new SignIn(false);
        var app = Web.Make(port, door, "setup");
        var gate = new object();

        app.MapGet("/api/plex", () =>
        {
            var found = FindPlex(docker);
            return new
            {
                zone = Environment.GetEnvironmentVariable("TZ") is { Length: > 0 } z ? z : null, browse = Directory.Exists(HostRoot), again = docker.Look(Name) != null,
                all = found.Select(f => { var c = docker.Look(f.Id); return new { f.Name, f.Image, f.Running, f.Folders, Reach(docker, c).url, unnamed = Unnamed(c) }; })
            };
        });
        app.MapPost("/api/folders", (At at) =>
        {
            if (!Directory.Exists(HostRoot)) return Web.No("This machine's folders weren't shared with the setup, so type the path.");
            string path = Path.GetFullPath("/" + (at.Path ?? "").Trim('/'));
            var d = new DirectoryInfo(HostRoot + path);
            if (!d.Exists) return Web.No("That folder isn't there.");
            // (a link leads somewhere in this container, not on the machine, so links aren't followed)
            var inside = d.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden, IgnoreInaccessible = true })
                .Select(x => x.Name).Where(n => path != "/" || n is not ("proc" or "sys" or "dev" or "run" or "boot" or "tmp")).Order(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
            var space = Files.Space(d.FullName);
            return Results.Ok(new { path, inside, free = space.total > 0 ? Text.Size(space.free) + " free" : "" });
        });
        app.MapPost("/api/try", (Plan p) => { lock (gate) return Try(docker, p); });
        app.MapPost("/api/compose", (Plan p) => new { text = Compose(p, Image(docker), Join(docker, p)) });
        app.MapPost("/api/make", (Plan p) =>
        {
            lock (gate) Make(docker, p);
            Console.WriteLine($"StormKeeper is set up, and answers on port {p.Port}. This setup closes by itself in a moment.");
            string code = null;
            for (int i = 0; i < 15 && code == null; i++, Thread.Sleep(1000))
            {
                // (the code for its first sign-in, so the person needn't go looking in its log)
                string said = docker.Said(Name);
                code = Regex.Match(said, "enter the code:  ([A-Z0-9]{4}-[A-Z0-9]{4})").Groups[1].Value is { Length: > 0 } c ? c : null;
                if (code == null && said.Contains(" started")) break;
            }
            return new { port = p.Port, code };
        });
        app.MapPost("/api/close", () => { _ = Task.Run(async () => { await Task.Delay(500); app.Lifetime.StopApplication(); }); });
        Web.SayCode(door.Code, "StormKeeper's setup is ready. It has control of Docker while it's open, so close it when you're done.");
        app.Run();
        return 0;
    }
}

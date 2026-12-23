using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PlexBackupApp;

// Updates, against a stand-in list of releases on 127.0.0.1, signed with a key made here. Nothing's installed: that's
// tests\update-for-real.ps1's.
//   Tests.exe <an empty working folder> updates
static partial class Tests
{
    /// <summary>GitHub's part: a list of releases, and their files.</summary>
    class StandIn : IDisposable
    {
        readonly TcpListener on = new(IPAddress.Loopback, 0);
        readonly Dictionary<string, byte[]> files = new();
        readonly List<object> releases = new();
        public readonly List<string> Asked = new();
        public string CutShort;                                  // this file stops half way
        public int Status = 200;
        public string Url => $"http://127.0.0.1:{((IPEndPoint)on.LocalEndpoint).Port}";

        public StandIn()
        {
            on.Start();
            new Thread(() => { while (true) { TcpClient c; try { c = on.AcceptTcpClient(); } catch (SocketException) { return; } ThreadPool.QueueUserWorkItem(_ => { try { Serve(c); } catch (Exception e) when (e is IOException or SocketException) { } finally { c.Dispose(); } }); } }) { IsBackground = true }.Start();
        }

        void Serve(TcpClient c)
        {
            var s = c.GetStream();
            var head = new StringBuilder();
            for (int b; !head.ToString().EndsWith("\r\n\r\n") && (b = s.ReadByte()) >= 0;) head.Append((char)b);
            string path = head.ToString().Split(' ')[1];
            lock (Asked) Asked.Add(head.ToString());
            byte[] body = path == "/releases" ? JsonSerializer.SerializeToUtf8Bytes(releases) : files.GetValueOrDefault(path);
            int code = path == "/releases" ? Status : body == null ? 404 : 200;
            s.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Length: {body?.Length ?? 0}\r\nConnection: close\r\n\r\n"));
            if (body != null) s.Write(body, 0, path == CutShort ? body.Length / 2 : body.Length);
        }

        public void Clear() { releases.Clear(); files.Clear(); Asked.Clear(); CutShort = null; Status = 200; }

        /// <summary>A release as release.ps1 makes one. The setup's other than what was signed when swap is given.</summary>
        public void Add(string version, ECDsa key, long built, bool draft = false, bool pre = false, bool? beta = null, byte[] swap = null, string says = null, bool list = true)
        {
            byte[] setup = Encoding.ASCII.GetBytes($"the setup of {version} " + new string('x', 300_000));
            byte[] l = JsonSerializer.SerializeToUtf8Bytes(new { version = says ?? version, size = setup.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(setup)), beta = beta ?? pre, built, notes = "- New in " + version });
            var mine = new Dictionary<string, byte[]> { ["PlexServerExtensionSetup.exe"] = swap ?? setup };
            if (list) { mine["release.json"] = l; mine["release.json.sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String(key.SignData(l, HashAlgorithmName.SHA256))); }
            foreach (var (n, b) in mine) files[$"/{version}/{n}"] = b;
            releases.Add(new { tag_name = "v" + version, draft, prerelease = pre, body = "not signed: never shown", assets = mine.Select(f => new { name = f.Key, size = f.Value.Length, browser_download_url = $"{Url}/{version}/{f.Key}" }).ToArray() });
        }
        public void Dispose() => on.Stop();
    }

    static void UpdateTests(string root)
    {
        Console.WriteLine("Updates");
        Env.StormAmpFolder = "none";
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var web = new StandIn();
        Env.UpdateFeed = web.Url + "/releases";
        Env.UpdateKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        string app = Path.Combine(root, "installed");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "unins000.exe"), "");
        int n = 0;
        Updates New(bool same = false)
        {
            if (!same) { Env.Data = Path.Combine(root, "data" + ++n); Directory.CreateDirectory(Env.Data); }
            return new Updates { Mine = new(1, 5, 0, 0), Built = 1000, App = app };
        }
        string Setup(string v) => Updates.SetupPath(v);

        // ---- the ordinary way
        web.Add("1.4.0", key, 900); web.Add("1.6.0", key, 2000); web.Add("1.7.0", key, 3000, draft: true); web.Add("1.8.0", key, 4000, pre: true);
        var u = New();
        var told = new List<string>();
        u.Told += (t, x, g) => told.Add(t);
        u.LookAndFetch();
        var a = u.State.Available;
        Check("a new release is found, downloaded, checked and told of once", a is { Version: "1.6.0", Ready: true, Notes: "- New in 1.6.0" } && File.Exists(Setup("1.6.0")) && told.Count == 1 && told[0].Contains("ready to install"), $"{a?.Version} {u.Error} {string.Join("|", told)}");
        u.LookAndFetch();
        Check("...and isn't downloaded or told of again", told.Count == 1 && web.Asked.Count(q => q.Contains("Setup.exe")) == 1);
        Check("...also after a restart", New(true).State.Available is { Version: "1.6.0", Ready: true });
        var heads = web.Asked.SelectMany(q => q.Split("\r\n").Skip(1)).Where(h => h != "").Select(h => h.Split(':')[0].ToLower()).Distinct().Order().ToList();
        Check("nothing about the person or the PC is sent", heads.SequenceEqual(new[] { "accept", "host", "user-agent" }) && web.Asked.All(q => q.Contains("User-Agent: Plex-Server-Extension\r\n")), string.Join(", ", heads));
        u.Choose(UpdateMode.Ask, true);
        Check("choosing Beta drops what was on offer", u.State.Available == null && !File.Exists(Setup("1.6.0")));
        u.LookAndFetch();
        Check("...and offers the beta", u.State.Available is { Version: "1.8.0", Beta: true, Ready: true });
        u.Skip("1.8.0"); u.LookAndFetch();
        Check("a skipped version isn't offered, nor an older one instead", u.State.Available == null && !File.Exists(Setup("1.8.0")));
        web.Add("1.9.0", key, 5000); u.LookAndFetch();
        Check("...but a newer one is", u.State.Available?.Version == "1.9.0");

        // ---- Tell Me and Off
        u = New(); u.Choose(UpdateMode.Tell, false); u.LookAndFetch();
        Check("Tell Me says so and downloads nothing", u.State.Available is { Version: "1.9.0", Ready: false } && !File.Exists(Setup("1.9.0")));
        Env.UpdateWait = TimeSpan.Zero;
        u = New(); u.Choose(UpdateMode.Off, false); web.Asked.Clear(); u.Tick(DateTime.Now); Thread.Sleep(500);
        Check("Off asks GitHub nothing", web.Asked.Count == 0);
        u.Choose(UpdateMode.Ask, false); u.Tick(DateTime.Now);
        for (int i = 0; i < 50 && u.State.Available?.Ready != true; i++) Thread.Sleep(100);
        int asked = web.Asked.Count;
        u.Tick(DateTime.Now.AddHours(20)); Thread.Sleep(500);
        Check("it looks by itself, and not again for a day", u.State.Available?.Ready == true && web.Asked.Count == asked);
        u.Tick(DateTime.Now.AddHours(25)); Thread.Sleep(500);
        Check("...then again", web.Asked.Count > asked);

        // ---- what's never taken
        void Refused(string what, string says, Action make, bool look = false)
        {
            web.Clear(); make();
            var t = New(); int n = 0; t.Told += (_, _, _) => n++;
            t.LookAndFetch();
            Check(what, t.State.Available?.Ready != true && (look || t.State.Available == null) && (says == null ? t.Error == "" : t.Error.Contains(says)) && n == 0 && !File.Exists(Setup("1.6.0")) && !File.Exists(Setup("1.6.0") + ".part"), $"{t.State.Available?.Version} '{t.Error}' {n}");
        }
        byte[] same = Encoding.ASCII.GetBytes("the setup of 1.6.0 " + new string('y', 300_000));
        Refused("a setup that's been changed (the same size) is deleted", "isn't the one the project signed", () => web.Add("1.6.0", key, 2000, swap: same), true);
        Refused("...and one of another size isn't even downloaded", "doesn't agree", () => web.Add("1.6.0", key, 2000, swap: same[..^5]));
        Refused("a list signed with another key", "isn't signed with the project's key", () => web.Add("1.6.0", other, 2000));
        Refused("no signed list", "has no signed list", () => web.Add("1.6.0", key, 2000, list: false));
        Refused("another release's signed list", "doesn't agree", () => web.Add("1.6.0", key, 2000, says: "1.5.9"));
        Refused("an older release, or the same", null, () => { web.Add("1.4.0", key, 5000); web.Add("1.5.0", key, 5000); });
        Refused("a higher number built before this copy", null, () => web.Add("1.6.0", key, 999));
        Refused("a beta its release calls stable", null, () => web.Add("1.6.0", key, 2000, beta: true));
        Refused("a download that's cut short", "cut short", () => { web.Add("1.6.0", key, 2000); web.CutShort = "/1.6.0/PlexServerExtensionSetup.exe"; }, true);
        Refused("GitHub saying it's had too many questions: no notification", "too many questions", () => { web.Add("1.6.0", key, 2000); web.Status = 403; });
        web.Clear(); web.Add("1.6.0", key, 2000); web.Add("1.7.0", other, 3000);
        u = New(); u.LookAndFetch();
        Check("one that can't be taken doesn't hide a good one below it", u.State.Available is { Version: "1.6.0", Ready: true });

        // ---- offline
        string feed = Env.UpdateFeed;
        Env.UpdateFeed = "http://127.0.0.1:1/releases";
        u = New(); int notices = 0; u.Told += (_, _, _) => notices++;
        u.LookAndFetch();
        Check("offline: no notification, only said in the window", notices == 0 && u.Error.Contains("couldn't be reached") && u.State.LastLook == default, u.Error);
        Env.UpdateFeed = feed;

        // ---- when it may install
        u = New(); u.LookAndFetch();
        var now = DateTime.Now; var long_ago = now.AddHours(-1);
        Updates.Want W(bool open = false, bool busy = false, DateTime? last = null, DateTime? next = null) => u.Now(now, open, busy, last ?? long_ago, next);
        Check("Download and Ask waits to be told", W() == Updates.Want.Nothing);
        u.Ask(Updates.Want.Install);
        Check("Install Now waits only for what's running", W(busy: true) == Updates.Want.Nothing && W(open: true, last: now) == Updates.Want.Install);
        u.Ask(Updates.Want.Nothing); u.Choose(UpdateMode.Auto, false);
        Check("Automatic installs when it's quiet", W() == Updates.Want.Install && W(next: now.AddHours(1)) == Updates.Want.Install);
        Check("...not while a job runs, just after one, just before one, one that's overdue, or with the window open",
            W(busy: true) == 0 && W(last: now.AddMinutes(-5)) == 0 && W(next: now.AddMinutes(20)) == 0 && W(next: now.AddMinutes(-1)) == 0 && W(open: true) == 0);
        Store.SaveTo(Updates.PathOf("result.json"), new UpdateResult { Tried = "1.6.0", Message = "Updating to 1.6.0 didn't work", At = now });
        told.Clear(); u.Told += (t, x, g) => told.Add($"{t} {g}");
        u.Tick(now);
        Check("one that didn't take is said, and Automatic leaves it alone", told.Count == 1 && told[0].EndsWith("False") && W() == Updates.Want.Nothing && u.State.Last?.Ok == false);
        u.Ask(Updates.Want.Install);
        Check("...but Install Now can try it again", W() == Updates.Want.Install);
        using (var f = new FileStream(Setup("1.6.0"), FileMode.Open)) f.WriteByte(1);
        string why = null; try { u.Start(Updates.Want.Install); } catch (UpdateException e) { why = e.Message; }
        Check("a setup changed since it was checked isn't run", why != null && u.State.Available.Ready == false && !File.Exists(Updates.PathOf("job.json")), why);

        // ---- Developer Mode, and copies that weren't installed
        u = New(); u.LookAndFetch(); u.Ask(Updates.Want.Install);
        Check("Developer Mode is off to begin with", !u.State.Developer && W() == Updates.Want.Install);
        u.SetDeveloper(true); web.Asked.Clear();
        Check("Developer Mode drops what was downloaded and asked for", u.State.Available == null && !File.Exists(Setup("1.6.0")) && W() == Updates.Want.Nothing);
        u.LookAndFetch(); u.Fetch(); u.Tick(now.AddDays(3)); Thread.Sleep(300);
        why = null; try { u.Ask(Updates.Want.Install); } catch (UpdateException e) { why = e.Message; }
        Check("...and nothing's looked for or installed while it's on", web.Asked.Count == 0 && why == Updates.DeveloperWhy);
        Check("...also after a restart", New(true).WhyNot == Updates.DeveloperWhy);
        u.SetDeveloper(false); u.LookAndFetch();
        Check("turned off, releases are back", u.State.Available is { Version: "1.6.0", Ready: true });
        u = New(); u.App = Path.Combine(root, "dist"); web.Asked.Clear(); u.LookAndFetch(); u.Tick(now.AddDays(3)); Thread.Sleep(300);
        Check("a copy run from a build folder never updates itself", u.WhyNot != null && web.Asked.Count == 0);

        // ---- a fork's own releases
        Env.UpdateFeed = null;
        Directory.CreateDirectory(Updates.Folder);
        Check("releases come from this project", Updates.Feed() is ("https://api.github.com/repos/Link1565v2/Plex-Server-Extension/releases?per_page=30", Updates.PublicKey, null));
        File.WriteAllText(Updates.PathOf("feed.json"), "{\"Repo\": \"someone/their-fork\", \"Key\": \"abc\"}");
        Check("...or a fork's, with its own key", Updates.Feed() is ("https://api.github.com/repos/someone/their-fork/releases?per_page=30", "abc", "someone/their-fork"));
        foreach (string wrong in new[] { "{\"Repo\": \"someone/their-fork\"}", "{\"Repo\": \"../x?y\", \"Key\": \"abc\"}", "nonsense" })
        {
            File.WriteAllText(Updates.PathOf("feed.json"), wrong);
            why = null; try { Updates.Feed(); } catch (UpdateException e) { why = e.Message; }
            Check("a feed.json that isn't right is said, not passed over", why != null, wrong);
        }
        Env.UpdateFeed = Env.UpdateKey = null;
    }
}

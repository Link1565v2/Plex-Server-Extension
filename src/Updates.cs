using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PlexBackupApp;

public enum UpdateMode { Off, Tell, Ask, Auto }

/// <summary>A release on offer, as its signed list (release.json, tools\sign_release.ps1) says.</summary>
public class Release
{
    public string Version { get; set; } = "";
    public bool Beta { get; set; }
    public string Notes { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public long Built { get; set; }                      // when it was built (seconds, UTC)
    public string Url { get; set; } = "";
    public bool Ready { get; set; }                      // fetched and checked
    public string List { get; set; } = "";               // the signed list itself, as it came, and its signature (both base64):
    public string Signature { get; set; } = "";          // checked again just before it's installed
}

public class UpdateResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string Tried { get; set; } = "";              // the version that didn't take, if one didn't
    public DateTime At { get; set; }
}

/// <summary>updates.json, beside the settings.</summary>
public class UpdateState
{
    public UpdateMode Mode { get; set; } = UpdateMode.Ask;
    public bool Beta { get; set; }
    public bool Developer { get; set; }
    public string Skip { get; set; } = "";
    public string Failed { get; set; } = "";             // didn't install: Automatic doesn't try that one again
    public string Told { get; set; } = "";               // the version there's been a notification about
    public DateTime LastLook { get; set; }
    public Release Available { get; set; }
    public UpdateResult Last { get; set; }
}

/// <summary>Someone's own releases, for a fork: updates\feed.json, {"Repo": "owner/name", "Key": "its public key"}.</summary>
public class OwnFeed { public string Repo { get; set; } = ""; public string Key { get; set; } = ""; }

/// <summary>What the updater (Handover.cs) is asked to do: updates\job.json.</summary>
public class UpdateJob
{
    public bool RollBack { get; set; }
    public string Version { get; set; } = "";
    public string From { get; set; } = "";
    public string App { get; set; } = "";                // the folder it's installed in
    public int Pid { get; set; }                         // the app that's closing
    public string List { get; set; } = "";
    public string Signature { get; set; } = "";
}

public class UpdateException(string message) : Exception(message);

/// <summary>New versions, from the project's releases on GitHub, much as StormAmp's server has them. No sign-in, and nothing
/// about the person or the PC is sent. Only a release whose list is signed with the project's own key is taken, and only the
/// setup that list names (size and SHA-256). Installing is Handover's, once the app has closed.</summary>
public class Updates
{
    // (a fork changes these two, or has an updates\feed.json; tools\make_release_key.ps1 makes a key)
    public const string Repo = "Link1565v2/Plex-Server-Extension";
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjDohp2AbCmVQMKmIQ8kVcNAevkIDn8I/eg3W0+0crD850DR3QOPa+Wp/2pzJx83kZLZ5nBEYwcG+tQoASUMpCw==";

    public const string ListName = "release.json", SignatureName = ListName + ".sig";
    public static readonly TimeSpan Every = TimeSpan.FromDays(1), Again = TimeSpan.FromHours(1);
    public const string DeveloperWhy = "Developer Mode is on, so releases aren't looked for, downloaded or installed: an update would replace your own build. Turn it off to update from releases again.";

    public static string Folder => Store.PathOf("updates");
    public static string PathOf(string name) => Path.Combine(Folder, name);
    public static string SetupPath(string version) => PathOf($"PlexServerExtensionSetup-{version}.exe");

    // ---- what's running (a test says its own)
    public Version Mine = Normal(typeof(Updates).Assembly.GetName().Version);
    public long Built = long.TryParse(typeof(Updates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Built")?.Value, out long b) ? b : 0;
    public string App = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    readonly UpdateState state = Store.Load<UpdateState>("updates.json");
    readonly object gate = new();
    readonly DateTime began = DateTime.Now;
    CancellationTokenSource stop = new();
    DateTime tried = DateTime.MinValue;
    bool working;

    public event Action Changed;
    public event Action<string, string, bool> Told;      // title, text, good

    public bool Looking { get; private set; }
    public string Error { get; private set; } = "";      // why the last look or fetch didn't work: shown in the window, never a notification
    long got;
    public bool Fetching { get; private set; }
    public long Got => Interlocked.Read(ref got);

    public UpdateState State { get { lock (gate) return JsonSerializer.Deserialize<UpdateState>(JsonSerializer.Serialize(state)); } }
    public string MineText => Show(Mine);

    public static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    public static string Show(Version v) => v.Revision > 0 ? v.ToString(4) : v.ToString(3);
    /// <summary>"v1.2.3" or "1.2.3"; null for anything else.</summary>
    public static Version Read(string s) => Regex.Match(s ?? "", @"\Av?(\d{1,6}(\.\d{1,6}){1,3})\z") is { Success: true } m ? Normal(Version.Parse(m.Groups[1].Value)) : null;

    void Save() { Store.Save("updates.json", state); }
    void Tell() => Changed?.Invoke();

    // ------------------------------------------------------------ where from
    static OwnFeed Own() => File.Exists(PathOf("feed.json")) ? Store.Read<OwnFeed>(PathOf("feed.json")) : null;

    /// <summary>The address releases are listed at, and the key they're signed with. A feed.json that isn't right is said, never
    /// passed over for this project's own releases: those would replace the fork.</summary>
    public static (string url, string key, string own) Feed()
    {
        if (Env.UpdateFeed != null) return (Env.UpdateFeed, Env.UpdateKey ?? PublicKey, null);
        OwnFeed o;
        try { o = Own(); } catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { throw new UpdateException("updates\\feed.json couldn't be read: " + e.Message); }
        if (o == null) return (Address(Repo), PublicKey, null);
        if (!Regex.IsMatch(o.Repo ?? "", @"\A[\w.-]+/[\w.-]+\z") || string.IsNullOrWhiteSpace(o.Key)) throw new UpdateException("updates\\feed.json needs a Repo (owner/name) and the Key its releases are signed with.");
        return (Address(o.Repo), o.Key, o.Repo);
    }
    static string Address(string repo) => $"https://api.github.com/repos/{repo}/releases?per_page=30";

    // (the test's own feed is on this PC)
    static bool Safe(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || Env.UpdateFeed != null && u.Scheme == "http" && u.Host == "127.0.0.1");

    // ------------------------------------------------------------ whether it may
    /// <summary>Why this copy doesn't update itself, or null.</summary>
    public string WhyNot
    {
        get
        {
            lock (gate) if (state.Developer) return DeveloperWhy;
            return File.Exists(Path.Combine(App, "unins000.exe")) ? null : "This copy wasn't installed with its setup (it's run from a folder it was built in, say), so it doesn't update itself.";
        }
    }

    void Allowed() { if (WhyNot is string why) throw new UpdateException(why); }

    // ------------------------------------------------------------ choices
    public void Choose(UpdateMode mode, bool beta)
    {
        lock (gate)
        {
            state.Mode = mode;
            if (beta != state.Beta) { state.Beta = beta; Drop(); state.LastLook = default; tried = DateTime.MinValue; }
            Save();
        }
        Tell();
    }

    public void Skip(string version)
    {
        lock (gate) { state.Skip = version; if (version == "") { state.LastLook = default; tried = DateTime.MinValue; } else if (state.Available?.Version == version) Drop(); Save(); }
        Tell();
    }

    public void SetDeveloper(bool on)
    {
        lock (gate)
        {
            if (state.Developer == on) return;
            state.Developer = on;
            Wanted = Want.Nothing;
            Error = "";
            stop.Cancel();                              // (one being fetched is given up)
            stop = new();
            Drop();
            state.LastLook = default; tried = DateTime.MinValue;
            Save();
        }
        Log.Write("Developer Mode turned " + (on ? "on: releases aren't looked for or installed" : "off: updating from releases again"));
        Tell();
    }

    /// <summary>(Holding the gate.) Nothing's on offer any more.</summary>
    void Drop()
    {
        state.Available = null;
        if (Wanted == Want.Install) Wanted = Want.Nothing;
        ClearSetups(null);
    }

    static void ClearSetups(string but)
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var f in Directory.GetFiles(Folder, "PlexServerExtensionSetup-*"))
            if (f != but) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------ looking
    static readonly HttpClient web = Client();
    static HttpClient Client()
    {
        var c = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20), UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Plex-Server-Extension");      // (GitHub wants one; the same for everybody)
        return c;
    }

    static async Task<byte[]> Get(string url, int limit, string accept, CancellationToken ct)
    {
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(TimeSpan.FromSeconds(60));
        using var q = new HttpRequestMessage(HttpMethod.Get, url);
        q.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        using var r = await web.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, time.Token);
        if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) throw new UpdateException("GitHub has had too many questions from this address for now. It's asked again later.");
        r.EnsureSuccessStatusCode();
        using var s = await r.Content.ReadAsStreamAsync(time.Token);
        var all = new MemoryStream();
        var buf = new byte[64 << 10];
        for (int n; (n = await s.ReadAsync(buf, time.Token)) > 0;)
        {
            all.Write(buf, 0, n);
            if (all.Length > limit) throw new UpdateException("More was sent than a release list should be.");
        }
        return all.ToArray();
    }

    /// <summary>Signed with this key? (ECDSA P-256, SHA-256: .NET has it built in.)</summary>
    public static bool Signed(byte[] list, string signature, string key)
    {
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
            return k.VerifyData(list, Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return false; }
    }

    /// <summary>What a signed list says, or an exception: nothing in it is taken before the signature is right.</summary>
    public static Release ReadList(byte[] list, string signature, string key)
    {
        if (!Signed(list, signature, key)) throw new UpdateException("isn't signed with the project's key");
        try
        {
            using var d = JsonDocument.Parse(list);
            var r = d.RootElement;
            var v = Read(r.GetProperty("version").GetString());
            var m = new Release
            {
                Version = v == null ? "" : Show(v), Size = r.GetProperty("size").GetInt64(), Sha256 = r.GetProperty("sha256").GetString().ToLowerInvariant(), Beta = r.GetProperty("beta").GetBoolean(),
                Built = r.GetProperty("built").GetInt64(), Notes = r.GetProperty("notes").GetString() ?? "", List = Convert.ToBase64String(list), Signature = signature.Trim()
            };
            if (v == null || m.Size <= 0 || m.Built <= 0 || !Regex.IsMatch(m.Sha256, @"\A[0-9a-f]{64}\z")) throw new UpdateException("has a list that isn't filled in properly");
            return m;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw new UpdateException("has a list that can't be read"); }
    }

    /// <summary>Looks now. True: it could. Whatever was wrong is in Error.</summary>
    public bool Look() => Work(() => Looking = true, async ct =>
    {
        try
        {
            await LookFor(ct);
            lock (gate) { ct.ThrowIfCancellationRequested(); state.LastLook = DateTime.Now; Save(); }
        }
        finally { Looking = false; }
    });

    /// <summary>One look or fetch at a time; false if it didn't work.</summary>
    bool Work(Action begin, Func<CancellationToken, Task> work)
    {
        CancellationToken ct;
        lock (gate) { if (working) return false; working = true; ct = stop.Token; }
        try
        {
            Error = "";
            Allowed();
            begin();
            Tell();
            work(ct).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception e)
        {
            // (offline, a time-out, GitHub busy: written down and shown in the window, nothing more. It's tried again later)
            lock (gate) if (ct.IsCancellationRequested) return false;
            Error = e is UpdateException or IOException or UnauthorizedAccessException ? e.Message : e is HttpRequestException { StatusCode: null } or OperationCanceledException ? "GitHub couldn't be reached. It's tried again later." : e is HttpRequestException { StatusCode: HttpStatusCode c } ? $"GitHub answered with an error ({(int)c}). It's tried again later." : e.Message;
            Log.Write("Updates: " + Error);
            return false;
        }
        finally { lock (gate) working = false; Tell(); }
    }

    async Task LookFor(CancellationToken ct)
    {
        var (url, key, _) = Feed();
        var newer = new List<(Version v, JsonElement r)>();
        bool beta; string skip;
        lock (gate) (beta, skip) = (state.Beta, state.Skip);
        using var d = JsonDocument.Parse(await Get(url, 4 << 20, "application/vnd.github+json", ct));
        if (d.RootElement.ValueKind != JsonValueKind.Array) throw new UpdateException("The list of releases isn't one.");
        static bool Is(JsonElement r, string what) => r.TryGetProperty(what, out var p) && p.ValueKind == JsonValueKind.True;
        foreach (var r in d.RootElement.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) continue;
            var v = Read(tag.GetString());
            if (v == null || v <= Mine || Is(r, "draft") || Is(r, "prerelease") && !beta) continue;
            newer.Add((v, r));
        }
        // (the newest first; one that can't be taken doesn't hide a good one below it, and is said if there's nothing else)
        string wrong = null;
        foreach (var (v, r) in newer.OrderByDescending(x => x.v))
        {
            string name = Show(v);
            if (name == skip) break;
            Release m;
            try { m = await Offer(v, r, key, ct); }
            catch (UpdateException e) { wrong ??= $"Release {name} {e.Message}, so it wasn't taken."; Log.Write($"Updates: release {name} {e.Message}, so it wasn't taken"); continue; }
            if (m.Beta && !beta) continue;
            if (m.Built <= Built) { Log.Write($"Updates: {name} was built before the copy that's here, so it isn't offered"); continue; }
            bool isNew;
            lock (gate)
            {
                // (a choice may have been changed while this was looking)
                ct.ThrowIfCancellationRequested();
                if (state.Beta != beta || state.Skip == name) return;
                isNew = state.Available?.Version != name;
                m.Ready = state.Available is { Ready: true } was && was.Sha256 == m.Sha256 && File.Exists(SetupPath(name));
                state.Available = m;
                Save();
            }
            if (isNew) Log.Write($"Updates: {name} is out (this is {MineText})");
            return;
        }
        lock (gate) { ct.ThrowIfCancellationRequested(); Drop(); Save(); }
        if (wrong != null) throw new UpdateException(wrong);
    }

    static async Task<Release> Offer(Version v, JsonElement r, string key, CancellationToken ct)
    {
        var files = new Dictionary<string, (string url, long size)>();
        if (r.TryGetProperty("assets", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach (var a in all.EnumerateArray())
                if (a.TryGetProperty("name", out var n) && a.TryGetProperty("browser_download_url", out var u) && a.TryGetProperty("size", out var z) && z.TryGetInt64(out long size))
                    files[n.GetString()] = (u.GetString(), size);
        const string setup = "PlexServerExtensionSetup.exe";
        if (!files.ContainsKey(ListName) || !files.ContainsKey(SignatureName) || !files.ContainsKey(setup)) throw new UpdateException("has no signed list");
        if (!new[] { ListName, SignatureName, setup }.All(f => Safe(files[f].url))) throw new UpdateException("has files that aren't at https addresses");
        var list = await Get(files[ListName].url, 64 << 10, "application/octet-stream", ct);
        var m = ReadList(list, Encoding.ASCII.GetString(await Get(files[SignatureName].url, 4 << 10, "application/octet-stream", ct)), key);
        if (m.Version != Show(v) || m.Size != files[setup].size) throw new UpdateException("doesn't agree with its signed list");
        m.Url = files[setup].url;
        return m;
    }

    // ------------------------------------------------------------ fetching
    public static string Hash(Stream s) => Convert.ToHexStringLower(SHA256.HashData(s));

    /// <summary>Is the setup that's been fetched still the one its list names?</summary>
    static bool Right(string file, Release m)
    {
        try { using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); return f.Length == m.Size && Hash(f) == m.Sha256; }
        catch (IOException) { return false; }
    }

    /// <summary>Fetches the setup on offer and checks it. True once it's ready to install.</summary>
    public bool Fetch() => Work(() => { Interlocked.Exchange(ref got, 0); Fetching = true; }, async ct =>
    {
        try
        {
            var m = State.Available ?? throw new UpdateException("There's no newer version to download.");
            string to = SetupPath(m.Version), part = to + ".part";
            if (!Right(to, m))
            {
                if (!Safe(m.Url)) throw new UpdateException("The setup isn't at an https address, so it wasn't downloaded.");
                Directory.CreateDirectory(Folder);
                ClearSetups(null);
                try
                {
                    using (var r = await web.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        r.EnsureSuccessStatusCode();
                        using var s = await r.Content.ReadAsStreamAsync(ct);
                        using var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                        var buf = new byte[256 << 10];
                        while (true)
                        {
                            using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            time.CancelAfter(TimeSpan.FromSeconds(60));       // (a minute with nothing at all: given up)
                            int n = await s.ReadAsync(buf, time.Token);
                            if (n == 0) break;
                            f.Write(buf, 0, n);
                            if (Interlocked.Add(ref got, n) > m.Size) throw new UpdateException("The setup is bigger than its signed list says, so it was deleted.");
                        }
                        f.Flush(true);
                    }
                    if (Got < m.Size) throw new UpdateException("The download was cut short. It's tried again later.");
                    if (!Right(part, m)) throw new UpdateException("The setup that came isn't the one the project signed, so it was deleted.");
                    lock (gate) { ct.ThrowIfCancellationRequested(); File.Move(part, to, true); }
                }
                catch (HttpIOException) { throw new UpdateException("The download was cut short. It's tried again later."); }
                finally { try { File.Delete(part); } catch (IOException) { } }
            }
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                if (state.Available?.Sha256 != m.Sha256) { ClearSetups(null); return; }     // (skipped, or another by now)
                state.Available.Ready = true;
                Save();
            }
            Log.Write($"Updates: {m.Version} is downloaded and checked, ready to install");
        }
        finally { Fetching = false; }
    });

    // ------------------------------------------------------------ by itself
    /// <summary>What the person has asked for, done as soon as nothing's running.</summary>
    public enum Want { Nothing, Install, RollBack }
    public Want Wanted { get; private set; }
    public void Ask(Want what) { lock (gate) { if (what != Want.Nothing) Allowed(); Wanted = what; } Tell(); }

    /// <summary>Every so often. Looks a couple of minutes after the start and then daily (an hour later if it couldn't), and
    /// fetches if that's chosen.</summary>
    public void Tick(DateTime now)
    {
        TakeResult();
        lock (gate) if (state.Available is Release a && (Read(a.Version) is not Version v || v <= Mine || a.Built <= Built)) { Drop(); Save(); }     // (installed since, this way or by hand)
        if (WhyNot != null) return;
        lock (gate)
        {
            if (state.Mode == UpdateMode.Off || working || now - began < Env.UpdateWait || now - tried < Again) return;
            bool look = now - state.LastLook > Every || state.LastLook > now;
            if (!look && !(state.Available is { Ready: false } && state.Mode >= UpdateMode.Ask)) return;
            tried = now;
            Task.Run(() => LookAndFetch(look));
        }
    }

    /// <param name="say">No notification when someone asked: they're told what was found there and then.</param>
    public void LookAndFetch(bool look = true, bool say = true)
    {
        if (look && !Look()) return;
        var s = State;
        if (s.Available is { Ready: false } && s.Mode >= UpdateMode.Ask) Fetch();
        lock (gate)
        {
            var a = state.Available;
            if (a == null || state.Told == a.Version || state.Mode == UpdateMode.Off || state.Mode >= UpdateMode.Ask && !a.Ready || state.Mode == UpdateMode.Auto && state.Failed != a.Version) return;
            state.Told = a.Version;
            Save();
            s = State;
        }
        if (say) Told?.Invoke($"Plex Server Extension {s.Available.Version} is {(s.Available.Ready ? "ready to install" : "out")}", "Click here to see what's new.", true);
    }

    /// <summary>What Check for Updates found, in a line.</summary>
    public string Found()
    {
        var a = State.Available;
        return WhyNot ?? (Error != "" ? Error : a == null ? $"Plex Server Extension {MineText} is up to date." : $"Plex Server Extension {a.Version} is {(a.Ready ? "ready to install" : "out")}.");
    }

    /// <summary>What may be done now: what was asked for, or an Automatic install when it's quiet: nothing has run for 15 minutes,
    /// nothing's due within the next 30, and the window's closed.</summary>
    public Want Now(DateTime now, bool windowOpen, bool busy, DateTime lastBusy, DateTime? nextJob)
    {
        if (busy || WhyNot != null) return Want.Nothing;
        lock (gate)
        {
            bool ready = state.Available is { Ready: true };
            if (Wanted == Want.RollBack || Wanted == Want.Install && ready) return Wanted;
            bool quiet = !windowOpen && now - lastBusy > Env.UpdateQuiet && !(nextJob < now.AddMinutes(30));
            return state.Mode == UpdateMode.Auto && ready && state.Failed != state.Available.Version && quiet ? Want.Install : Want.Nothing;
        }
    }

    // ------------------------------------------------------------ installing
    /// <summary>The version Roll Back would put back, or null.</summary>
    public string Previous => Handover.Kept();

    /// <summary>Writes down what's to be done and starts the updater, which waits for this app to close. The app has to close
    /// straight afterwards, and nothing may be running.</summary>
    public void Start(Want what)
    {
        lock (gate)
        {
            Wanted = Want.Nothing;
            Allowed();
            var job = new UpdateJob { App = App, From = MineText, Pid = Environment.ProcessId };
            if (what == Want.RollBack)
            {
                job.RollBack = true;
                job.Version = Previous ?? throw new UpdateException("There's no earlier version kept to go back to.");
            }
            else
            {
                var m = state.Available ?? throw new UpdateException("There's no newer version to install.");
                if (!m.Ready || !Right(SetupPath(m.Version), m)) { m.Ready = false; tried = DateTime.MinValue; Save(); throw new UpdateException("The downloaded setup isn't as it was when it was checked. It's downloaded again."); }
                (job.Version, job.List, job.Signature) = (m.Version, m.List, m.Signature);
            }
            Log.Write(job.RollBack ? $"Updates: going back to {job.Version}" : $"Updates: installing {job.Version}");
            Handover.Begin(job);
            // (the one gone back from isn't put straight on again)
            if (job.RollBack) { state.Skip = MineText; Save(); }
        }
    }

    /// <summary>How the last one went, once the updater has said.</summary>
    void TakeResult()
    {
        string f = PathOf("result.json");
        if (!File.Exists(f)) return;
        UpdateResult r;
        try { r = Store.Read<UpdateResult>(f); File.Delete(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return; }
        lock (gate)
        {
            state.Last = r;
            if (!string.IsNullOrEmpty(r.Tried)) state.Failed = r.Tried;
            Save();
        }
        Log.Write("Updates: " + r.Message);
        Told?.Invoke(r.Ok ? "Plex Server Extension" : "The update didn't work", r.Message, r.Ok);
        Tell();
    }
}

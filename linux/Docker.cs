using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PlexBackupApp;

/// <summary>Docker itself, through its socket. Only the setup helper has that, and only while it's open.</summary>
public class Docker : IDisposable
{
    public const string Socket = "/var/run/docker.sock";
    readonly HttpClient http = new(new SocketsHttpHandler
    {
        ConnectCallback = async (_, ct) =>
        {
            var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try { await s.ConnectAsync(new UnixDomainSocketEndPoint(Socket), ct); return new NetworkStream(s, true); }
            catch { s.Dispose(); throw; }
        }
    }) { BaseAddress = new Uri("http://docker"), Timeout = TimeSpan.FromMinutes(3) };

    public void Dispose() => http.Dispose();

    (HttpStatusCode code, string body) Send(HttpMethod how, string path, JsonNode body = null)
    {
        using var req = new HttpRequestMessage(how, path);
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        try
        {
            using var res = http.Send(req);
            using var r = new StreamReader(res.Content.ReadAsStream());
            return (res.StatusCode, r.ReadToEnd());
        }
        catch (Exception e) when (e is HttpRequestException or SocketException) { throw new BackupException($"Docker can't be reached through {Socket}. Was it shared with this container?"); }
        catch (OperationCanceledException) { throw new BackupException("Docker took too long to answer."); }
    }

    /// <summary>Docker's answer, or its own words for what's wrong.</summary>
    string Do(HttpMethod how, string path, JsonNode body = null)
    {
        var (code, said) = Send(how, path, body);
        if ((int)code < 400) return said;
        try { said = JsonNode.Parse(said)?["message"]?.GetValue<string>() ?? said; } catch (JsonException) { }
        throw new BackupException("Docker said: " + said.Trim());
    }

    /// <summary>What Docker runs on: Docker Desktop keeps it in a small Linux of its own, on Windows, Mac or Linux.</summary>
    public (bool desktop, bool windows) On()
    {
        var i = JsonNode.Parse(Do(HttpMethod.Get, "/info"));
        bool desktop = (i["OperatingSystem"]?.GetValue<string>() ?? "").StartsWith("Docker Desktop");
        return (desktop, desktop && (i["KernelVersion"]?.GetValue<string>() ?? "").Contains("microsoft", StringComparison.OrdinalIgnoreCase));
    }

    static string E(string s) => Uri.EscapeDataString(s);
    public JsonArray All() => JsonNode.Parse(Do(HttpMethod.Get, "/containers/json?all=1")).AsArray();
    /// <summary>Null when there's no such container.</summary>
    public JsonNode Look(string name) => Send(HttpMethod.Get, $"/containers/{E(name)}/json") is (HttpStatusCode.OK, var s) ? JsonNode.Parse(s) : null;
    public JsonNode Network(string name) => Send(HttpMethod.Get, $"/networks/{E(name)}") is (HttpStatusCode.OK, var s) ? JsonNode.Parse(s) : null;
    public void Connect(string network, string id) => Do(HttpMethod.Post, $"/networks/{E(network)}/connect", new JsonObject { ["Container"] = id });
    public string Create(string name, JsonNode what) => JsonNode.Parse(Do(HttpMethod.Post, "/containers/create?name=" + E(name), what))["Id"].GetValue<string>();
    public void Start(string id) => Do(HttpMethod.Post, $"/containers/{E(id)}/start");
    public void Stop(string id) => Do(HttpMethod.Post, $"/containers/{E(id)}/stop?t=20");
    public void Rename(string id, string to) => Do(HttpMethod.Post, $"/containers/{E(id)}/rename?name={E(to)}");
    /// <summary>Never its volumes (v=1): one attached to Plex's container counts Plex's among its own.</summary>
    public void Remove(string id) => Do(HttpMethod.Delete, $"/containers/{E(id)}?force=1");
    public int Wait(string id) => JsonNode.Parse(Do(HttpMethod.Post, $"/containers/{E(id)}/wait"))["StatusCode"].GetValue<int>();
    /// <summary>(Of one made with a terminal: otherwise Docker mixes its own bytes in.)</summary>
    public string Said(string id) => Do(HttpMethod.Get, $"/containers/{E(id)}/logs?stdout=1&stderr=1");
}

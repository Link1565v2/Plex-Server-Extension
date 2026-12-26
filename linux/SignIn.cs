using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PlexBackupApp;

/// <summary>One password for the page. Until it's chosen, a code from its log is asked for, so whoever finds
/// the page first on the network can't take it. The password is kept only as a salted hash, and so is each sign-in.</summary>
public class SignIn
{
    public const string FileName = "sign-in.json";
    const int Rounds = 600_000, Days = 30;

    public class Kept { public string Salt { get; set; } public string Hash { get; set; } public List<Session> Sessions { get; set; } = new(); }
    public class Session { public string Hash { get; set; } public DateTime Until { get; set; } }

    readonly object gate = new();
    readonly bool keep;
    /// <summary>A browser gives an address's cookies to every port on it, so the setup has one of its own.</summary>
    public string Cookie => keep ? "stormkeeper" : "stormkeeper-setup";
    readonly Kept kept;
    readonly Dictionary<IPAddress, (int tries, DateTime until)> wrong = new();
    /// <summary>What's asked for first, or null once there's a password.</summary>
    public string Code { get; private set; }

    /// <param name="keep">Off for the setup helper: only the code, and nothing's written down.</param>
    public SignIn(bool keep)
    {
        this.keep = keep;
        kept = keep ? Store.Load<Kept>(FileName) : new Kept();
        if (kept.Hash != null) return;
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Code = RandomNumberGenerator.GetString(letters, 4) + "-" + RandomNumberGenerator.GetString(letters, 4);
    }

    public bool Chosen => Code == null;
    static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    static byte[] Slow(string password, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(password, salt, Rounds, HashAlgorithmName.SHA256, 32);
    static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a ?? ""), Encoding.UTF8.GetBytes(b ?? ""));
    void Save() { if (!keep) return; Store.Save(FileName, kept); File.SetUnixFileMode(Store.PathOf(FileName), UnixFileMode.UserRead | UnixFileMode.UserWrite); }

    /// <summary>How long this address has to wait after wrong tries, or null.</summary>
    string Wait(IPAddress who)
    {
        if (!wrong.TryGetValue(who, out var w) || w.until <= DateTime.UtcNow) return null;
        int s = (int)Math.Ceiling((w.until - DateTime.UtcNow).TotalSeconds);
        return $"Too many wrong tries. Try again in {(s > 90 ? $"{(s + 59) / 60} minutes" : $"{s} seconds")}.";
    }

    void Wrong(IPAddress who)
    {
        if (wrong.Count > 1000) foreach (var old in wrong.Where(w => w.Value.until < DateTime.UtcNow.AddHours(-1)).Select(w => w.Key).ToList()) wrong.Remove(old);
        int n = wrong.TryGetValue(who, out var w) ? w.tries + 1 : 1;
        // (five go free, then half a minute, doubling to a quarter of an hour)
        wrong[who] = (n, n < 5 ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(Math.Min(900, 30 * Math.Pow(2, n - 5))));
    }

    static string WhyNot(string password) => (password ?? "").Length < 8 ? "Use at least 8 characters." : password.Length > 200 ? "That's too long." : null;

    /// <summary>The token of a new sign-in, or why not.</summary>
    string Begin(out string token)
    {
        token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        kept.Sessions.RemoveAll(s => s.Until < DateTime.UtcNow);
        while (kept.Sessions.Count >= 50) kept.Sessions.RemoveAt(0);
        kept.Sessions.Add(new Session { Hash = Hash(token), Until = DateTime.UtcNow.AddDays(Days) });
        Save();
        return null;
    }

    public string First(IPAddress who, string code, string password, out string token)
    {
        token = null;
        lock (gate)
        {
            if (Code == null) return "A password has been chosen already. Sign in with it.";
            if (Wait(who) is string wait) return wait;
            if (!Same((code ?? "").Trim().ToUpperInvariant().Replace("-", ""), Code.Replace("-", ""))) { Wrong(who); return "That isn't the code. " + (Os.InContainer ? "It's in the log of StormKeeper's container." : "To see it, run: sudo stormkeeper code"); }
            if (!keep) return Begin(out token);
            if (WhyNot(password) is string why) return why;
            Set(password);
            wrong.Remove(who);
            return Begin(out token);
        }
    }

    void Set(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        kept.Salt = Convert.ToBase64String(salt);
        kept.Hash = Convert.ToBase64String(Slow(password, salt));
        kept.Sessions.Clear();
        Code = null;
    }

    public string Enter(IPAddress who, string password, out string token)
    {
        token = null;
        // (one at a time: checking is slow on purpose, and many at once would keep the processor busy)
        lock (gate)
        {
            if (Code != null) return "No password has been chosen yet.";
            if (Wait(who) is string wait) return wait;
            if ((password ?? "").Length > 200 || !Right(password)) { Wrong(who); return "That isn't the password."; }
            wrong.Remove(who);
            return Begin(out token);
        }
    }

    bool Right(string password) => CryptographicOperations.FixedTimeEquals(Slow(password ?? "", Convert.FromBase64String(kept.Salt)), Convert.FromBase64String(kept.Hash));

    /// <summary>Everyone else is signed out by it.</summary>
    public string Change(IPAddress who, string old, string password, out string token)
    {
        token = null;
        lock (gate)
        {
            if (Wait(who) is string wait) return wait;
            if (!Right(old)) { Wrong(who); return "The old password isn't right."; }
            if (WhyNot(password) is string why) return why;
            Set(password);
            return Begin(out token);
        }
    }

    public bool Has(string token) { if (string.IsNullOrEmpty(token)) return false; string h = Hash(token); lock (gate) return kept.Sessions.Any(s => s.Until > DateTime.UtcNow && Same(s.Hash, h)); }
    public void Leave(string token) { string h = Hash(token ?? ""); lock (gate) if (kept.Sessions.RemoveAll(s => s.Hash == h) > 0) Save(); }
}

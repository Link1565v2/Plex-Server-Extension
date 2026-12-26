namespace PlexBackupApp;

/// <summary>Reads the one thing ffmpeg leaves out of an MKV: each track's fuller language (LanguageBCP47: "es-419", where the
/// older field only has room for "spa"). Only looked at, a few kilobytes at the start; anything odd and nothing's said.</summary>
static class Mkv
{
    const uint Header = 0x1A45DFA3, Segment = 0x18538067, Tracks = 0x1654AE6B, Cluster = 0x1F43B675, Entry = 0xAE, Type = 0x83, Tag = 0x22B59D;
    const int Most = 8 << 20;

    /// <summary>Whether it is one, whatever it's called (one being made has another ending).</summary>
    public static bool Is(string file)
    {
        try { using var s = File.OpenRead(file); return Id(s) == Header; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    public static void Fuller(string file, Stereo.Media m)
    {
        List<(int type, string tag)> all;
        try { all = Read(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return; }
        foreach (var (kind, type) in new[] { ("audio", 2), ("subtitle", 0x11) })
        {
            var tags = all.Where(t => t.type == type).ToList();
            var tracks = m.Of(kind);
            if (tags.Count != tracks.Count) continue;
            // (only where it says more of the same language: where the two differ, what's been gone by up to now still is)
            for (int i = 0; i < tags.Count; i++) if (tags[i].tag.Contains('-') && Languages.SameLanguage(tags[i].tag, tracks[i].Language)) tracks[i].Fuller = tags[i].tag;
        }
    }

    static List<(int, string)> Read(string file)
    {
        using var s = File.OpenRead(file);
        var all = new List<(int, string)>();
        if (Id(s) != Header) return all;
        long header = Size(s) ?? throw new InvalidDataException();
        s.Position += header;
        if (Id(s) != Segment) return all;
        Size(s);
        while (s.Position < s.Length)
        {
            uint id = Id(s);
            long? size = Size(s);
            if (id == Cluster || size == null || size < 0 || size > s.Length - s.Position) return all;
            if (id != Tracks) { s.Position += size.Value; continue; }
            if (size > Most) return all;
            var bytes = new byte[size.Value];
            s.ReadExactly(bytes);
            foreach (var (what, body) in In(bytes))
            {
                if (what != Entry) continue;
                int type = 0; string tag = "";
                foreach (var (w, b) in In(body))
                    if (w == Type && b.Length > 0) type = b[^1];
                    else if (w == Tag) tag = System.Text.Encoding.ASCII.GetString(b).TrimEnd('\0');
                all.Add((type, tag));
            }
            return all;
        }
        return all;
    }

    static IEnumerable<(uint id, byte[] body)> In(byte[] b)
    {
        using var s = new MemoryStream(b);
        while (s.Position < s.Length)
        {
            uint id = Id(s);
            long size = Size(s) ?? -1;
            if (size < 0 || size > s.Length - s.Position) throw new InvalidDataException();
            var body = new byte[size];
            s.ReadExactly(body);
            yield return (id, body);
        }
    }

    static byte Next(Stream s) => s.ReadByte() is >= 0 and int b ? (byte)b : throw new EndOfStreamException();

    static uint Id(Stream s)
    {
        uint v = Next(s);
        for (int n = System.Numerics.BitOperations.LeadingZeroCount(v) - 24; n > 0; n--) { if (n > 3) throw new InvalidDataException(); v = v << 8 | Next(s); }
        return v;
    }

    /// <summary>Null: it doesn't say (one that was being recorded).</summary>
    static long? Size(Stream s)
    {
        int first = Next(s), n = System.Numerics.BitOperations.LeadingZeroCount((uint)first) - 24;
        if (n > 7) throw new InvalidDataException();
        long v = first & (0x7F >> n);
        bool none = v == 0x7F >> n;
        for (int i = 0; i < n; i++) { int b = Next(s); v = v << 8 | (long)b; none &= b == 0xFF; }
        return none ? null : v;
    }
}

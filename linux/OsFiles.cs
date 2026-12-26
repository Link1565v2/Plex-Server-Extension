using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PlexBackupApp;

/// <summary>What Stereo Sound asks of Linux about files and programs: the same names as src/OsFiles.cs has for Windows.</summary>
public static partial class Os
{
    public static readonly StringComparer NameOrder = StringComparer.Ordinal;
    public const string ReadOnlyHelp = "give their owner leave to write, with chmod u+w or by unticking Read-only in Windows, and it's done next time";

    public static string Program(string name) => name;
    public static IEnumerable<string> ProgramPlaces() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(p => p.StartsWith('/')).Concat(new[] { "/usr/local/bin", "/usr/bin" });

    static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0");
    [DllImport("libc", SetLastError = true)] static extern int link(byte[] file, byte[] name);
    [DllImport("libc", SetLastError = true)] static extern int rename(byte[] from, byte[] to);
    [DllImport("libc", SetLastError = true)] static extern int access(byte[] path, int how);
    [DllImport("libc", SetLastError = true)] static extern int chown(byte[] path, uint user, uint group);
    [DllImport("libc", SetLastError = true)] static extern IntPtr realpath(byte[] path, byte[] to);
    [DllImport("libc", SetLastError = true)] static extern nint getxattr(byte[] path, byte[] name, byte[] to, nint size);
    [DllImport("libc", SetLastError = true)] static extern int setxattr(byte[] path, byte[] name, byte[] value, nint size, int flags);

    /// <summary>How much a program has read and written; or how long it's worked, where that isn't told.</summary>
    public static ulong? Moved(Process p)
    {
        try
        {
            ulong all = 0; int found = 0;
            foreach (var l in File.ReadLines($"/proc/{p.Id}/io"))
                if ((l.StartsWith("rchar:") || l.StartsWith("wchar:")) && ulong.TryParse(l[6..].Trim(), out ulong n)) { all += n; found++; }
            if (found == 2) return all;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { p.Refresh(); return (ulong)p.TotalProcessorTime.Ticks; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    public static bool HardLink(string link_, string file) => link(Z(file), Z(link_)) == 0;

    /// <summary>A path with every link in it followed, or null when it isn't there.</summary>
    public static string Real(string path)
    {
        var b = new byte[4097];
        return realpath(Z(path), b) == IntPtr.Zero ? null : Encoding.UTF8.GetString(b, 0, Array.IndexOf(b, (byte)0));
    }

    [DllImport("libc", SetLastError = true)] static extern int open(byte[] path, int how);
    [DllImport("libc", SetLastError = true)] static extern int fsync(int file);
    [DllImport("libc", SetLastError = true)] static extern int close(int file);
    /// <summary>Renames are on the disk before what's done after them. (Some shares can't be asked for that.)</summary>
    public static void SettleNames(string folder)
    {
        int f = open(Z(folder), 0x80000);       // (to read; not passed on to ffmpeg)
        if (f < 0) return;
        fsync(f); close(f);
    }

    static bool Under(string path, string folder) => path == folder || path.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal);

    /// <summary>The folders whose films a person has said may be changed: nowhere else is ever written to for Stereo Sound.</summary>
    public static Func<IEnumerable<string>> Media = () => Array.Empty<string>();

    static string MediaOf(string real) => Media().Select(Real).Where(m => m != null && Under(real, m)).OrderByDescending(m => m.Length).FirstOrDefault();

    /// <summary>Where a film's original is kept: at the top of the folder a person chose, or of a disk mounted inside that, as
    /// a file can only be renamed within one of those.</summary>
    public static string TopFor(string file)
    {
        string real = Real(Path.GetDirectoryName(file)) ?? Path.GetDirectoryName(file), chosen = MediaOf(real), top = Mounts.Of(real)?.Top;
        return chosen == null ? top ?? real : top != null && Under(top, chosen) ? top : chosen;
    }

    /// <summary>Marked so that neither its owner, its group nor everybody may write to it. (With an access list, what looks like
    /// the group's leave is the most that anyone by name has, so the group's own is looked up.)</summary>
    public static bool ReadOnly(string file)
    {
        try
        {
            int mode = (int)File.GetUnixFileMode(file);
            if ((mode & 0x92) == 0) return true;                                   // (0222)
            if ((mode & 0x82) != 0 || Acl(file) is not byte[] acl) return false;    // (0202)
            for (int i = 4; i + 8 <= acl.Length; i += 8) if (BitConverter.ToUInt16(acl, i) == 4) return (BitConverter.ToUInt16(acl, i + 2) & 2) == 0;
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool CanWriteIn(string folder) => access(Z(folder), 3) == 0;

    public static string WhyNotChange(string file)
    {
        string dir = Path.GetDirectoryName(file);
        if (new FileInfo(file).LinkTarget != null) return "It's a link to a file somewhere else, so it's left alone.";
        if (Real(dir) is not string real) return $"StormKeeper can't see {dir}.";
        if (MediaOf(real) == null) return $"StormKeeper hasn't been given {dir} to change films in.";
        return !CanWriteIn(real) ? $"StormKeeper isn't allowed to write in {dir}." : WhyNotOwn(file, real);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long at, string why)> owns = new();

    /// <summary>Tried with a small file beside it, before hours of work: whether a new file can be the same people's. Once for all
    /// those alike on a disk, and again after ten minutes.</summary>
    static string WhyNotOwn(string file, string dir)
    {
        string name = null;
        try
        {
            var was = Look_(file);
            string alike = $"{Mounts.Of(dir)?.Top}|{Look_(dir).Group}|{File.GetUnixFileMode(dir) & UnixFileMode.SetGroup}|{was}|{Acl(file) != null}";
            if (owns.TryGetValue(alike, out var had) && Environment.TickCount64 - had.at < 600_000) return had.why;
            string why = null;
            name = Path.Combine(dir, ".stormkeeper-try-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(name, "");
            try { SameOrigin(file, name); } catch (BackupException e) { why = e.Message; }
            owns[alike] = (Environment.TickCount64, why);
            return why;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "StormKeeper can't write beside it: " + e.Message; }
        finally { if (name != null) try { File.Delete(name); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Tried with an empty file: some disks look like one but aren't (Btrfs's subvolumes, disks joined together).</summary>
    public static string WhyNotKeep(string file, string folder)
    {
        string name = ".stormkeeper-try-" + Guid.NewGuid().ToString("N"), here = Path.Combine(Path.GetDirectoryName(file), name), there = Path.Combine(folder, name);
        try
        {
            File.WriteAllText(here, "");
            if (rename(Z(here), Z(there)) == 0) return null;
            int no = Marshal.GetLastPInvokeError();
            return no == 18 ? $"Its original can't be moved to {folder}, which is on another disk or share. Choose a folder on the same one, or don't keep originals."
                : $"Its original can't be moved to {folder}: {Marshal.GetPInvokeErrorMessage(no)}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "StormKeeper can't write beside it: " + e.Message; }
        finally { foreach (var f in new[] { here, there }) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    // ------------------------------------------------------------ whose a new file is
    const string AclName = "system.posix_acl_access";
    record struct Owned(uint User, uint Group, int Mode);
    static Owned Look_(string file)
    {
        var b = new byte[256];
        if (statx(-100, Z(file), 0, 0x7FF, b) != 0) throw new IOException("It couldn't be looked at: " + file);
        return new(BitConverter.ToUInt32(b, 20), BitConverter.ToUInt32(b, 24), BitConverter.ToUInt16(b, 28) & 0x1FF);
    }

    static byte[] Acl(string file)
    {
        var b = new byte[65536];
        nint n = getxattr(Z(file), Z(AclName), b, b.Length);
        return n <= 0 ? null : b[..(int)n];
    }

    [DllImport("libc")] static extern IntPtr getpwuid(uint user);
    [DllImport("libc")] static extern int getgrouplist(IntPtr name, uint group, uint[] groups, ref int count);
    static readonly object people = new();
    /// <summary>Whether a user is known here to be in a group.</summary>
    static bool Belongs(uint user, uint group)
    {
        lock (people)
        {
            IntPtr p = getpwuid(user);
            if (p == IntPtr.Zero) return false;
            uint own = (uint)Marshal.ReadInt32(p, 2 * IntPtr.Size + 4);
            var all = new uint[4096]; int n = all.Length;
            return own == group || getgrouplist(Marshal.ReadIntPtr(p), own, all, ref n) >= 0 && all.Take(n).Contains(group);
        }
    }

    /// <summary>The new film is the same people's as the original. StormKeeper isn't root, so mostly it can't give a file to
    /// somebody else: then it stays the new one's owner. The old one mostly can do the same as before through the group (and
    /// root always can); else those who had the original are given the same leave by name (an access list). Where a disk has no
    /// such lists, the film's left as it was rather than taken from its owner.</summary>
    public static void SameOrigin(string from, string to)
    {
        var was = Look_(from);
        var now = Look_(to);
        if ((now.User, now.Group) != (was.User, was.Group) && chown(Z(to), was.User, was.Group) != 0 && now.Group != was.Group) chown(Z(to), uint.MaxValue, was.Group);
        now = Look_(to);
        var acl = Acl(from);
        if (now.Mode != was.Mode) try { File.SetUnixFileMode(to, (UnixFileMode)was.Mode); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        bool same = (now.User, now.Group) == (was.User, was.Group);
        if (acl == null && Acl(to) == null && Look_(to).Mode == was.Mode)
        {
            if (same) return;
            int owner = was.Mode >> 6 & 7, group = was.Mode >> 3 & 7;
            // (everybody may do all that its owner and group could, so whose it is makes no odds: how a folder of Windows' looks in Docker Desktop)
            if (((owner | group) & ~was.Mode & 7) == 0) return;
            if (now.Group == was.Group && (owner & 6) == 6 && (was.User == 0 || (owner & ~group) == 0 && Belongs(was.User, was.Group))) return;
        }
        var want = same && acl != null ? acl : SharedAcl(acl, was, now);
        if (setxattr(Z(to), Z(AclName), want, want.Length, 0) != 0) throw new BackupException("Its owner couldn't be given the new file, and this disk doesn't keep lists of who else may use one, so it's left as it is.");
    }

    /// <summary>What the original's permissions come to when the file belongs to someone else.</summary>
    static byte[] SharedAcl(byte[] acl, Owned was, Owned now)
    {
        const int UserObj = 1, User = 2, GroupObj = 4, Group = 8, Mask = 16, Other = 32;
        const uint None = uint.MaxValue;
        var all = new List<(int tag, int may, uint id)>();
        if (acl != null) for (int i = 4; i + 8 <= acl.Length; i += 8) all.Add((BitConverter.ToUInt16(acl, i), BitConverter.ToUInt16(acl, i + 2), BitConverter.ToUInt32(acl, i + 4)));
        else all.AddRange(new[] { (UserObj, was.Mode >> 6 & 7, None), (GroupObj, was.Mode >> 3 & 7, None), (Other, was.Mode & 7, None) });
        int May(int tag, int otherwise) => all.Where(a => a.tag == tag).Select(a => a.may).DefaultIfEmpty(otherwise).First();
        int mask = May(Mask, 7), owner = May(UserObj, 6), group = May(GroupObj, 0) & mask, other = May(Other, 0);
        var made = all.Where(a => a.tag is User or Group).Select(a => (a.tag, may: a.may & mask, a.id)).ToList();
        if (now.User != was.User)
        {
            made.RemoveAll(a => a.tag == User && (a.id == now.User || a.id == was.User));
            made.Add((User, owner, was.User));
        }
        if (now.Group != was.Group)
        {
            made.RemoveAll(a => a.tag == Group && a.id == was.Group);
            made.Add((Group, group, was.Group));
            group = other;
        }
        if (made.Count > 0) made.Add((Mask, made.Aggregate(group, (m, a) => m | a.may), None));
        made.Add((UserObj, owner | 6, None)); made.Add((GroupObj, group, None)); made.Add((Other, other, None));
        var s = new MemoryStream();
        s.Write(BitConverter.GetBytes(2));
        foreach (var (tag, may, id) in made.OrderBy(a => a.tag).ThenBy(a => a.id)) { s.Write(BitConverter.GetBytes((ushort)tag)); s.Write(BitConverter.GetBytes((ushort)may)); s.Write(BitConverter.GetBytes(id)); }
        return s.ToArray();
    }
}

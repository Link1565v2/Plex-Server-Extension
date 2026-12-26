using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlexBackupApp;

/// <summary>What Stereo Sound asks of Windows about files and programs (linux\OsFiles.cs has the same names).</summary>
public static partial class Os
{
    public static readonly StringComparer NameOrder = StringComparer.OrdinalIgnoreCase;
    public const string ReadOnlyHelp = "take Read-only off in a file's Properties and it's done next time";

    public static string Program(string name) => name + ".exe";

    /// <summary>Where ffmpeg could be, besides beside this app.</summary>
    public static IEnumerable<string> ProgramPlaces()
    {
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            foreach (var p in (Environment.GetEnvironmentVariable("PATH", target) ?? "").Split(';')) yield return p.Trim().Trim('"');
        string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
        List<string> more;
        try { more = Directory.Exists(winget) ? Directory.EnumerateDirectories(winget, "*FFmpeg*").SelectMany(d => Directory.EnumerateFiles(d, "ffmpeg.exe", SearchOption.AllDirectories)).Select(Path.GetDirectoryName).ToList() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var d in more) yield return d;
    }

    [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, Read, Write, Other; }
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr process, out IoCounters io);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLink(string link, string file, IntPtr none);

    /// <summary>How much a program has read and written, or null when it can't be told.</summary>
    public static ulong? Moved(Process p) => GetProcessIoCounters(p.Handle, out var io) ? io.Read + io.Write : null;

    /// <summary>Gives a file a second name. False where the drive has no such thing.</summary>
    public static bool HardLink(string link, string file) => CreateHardLink(link, file, IntPtr.Zero);

    /// <summary>The top of the drive the file is really on, so keeping its original is a rename and never a copy. Mostly
    /// that's the drive letter; but a folder on the way may be another drive mounted there (then that folder is the top),
    /// or a link to somewhere else (then it's the top of wherever that is).</summary>
    public static string TopFor(string file, int depth = 0)
    {
        try
        {
            for (var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(file))); d?.Parent != null; d = d.Parent)
            {
                if (!d.Exists || !d.Attributes.HasFlag(FileAttributes.ReparsePoint) || d.LinkTarget is not string to) continue;
                if (to.Contains("Volume{", StringComparison.OrdinalIgnoreCase)) return d.FullName;
                if (depth < 8) return TopFor(Path.Combine(Path.GetFullPath(to, d.Parent.FullName), "x"), depth + 1);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return Path.GetPathRoot(Path.GetFullPath(file));
    }

    /// <summary>Renames are on the disk before what's done after them. (NTFS sees to that by itself.)</summary>
    public static void SettleNames(string folder) { }

    public static bool ReadOnly(string file)
    {
        try { return (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Why a film can't be changed because of where it is, or null.</summary>
    public static string WhyNotChange(string file) => null;
    /// <summary>Why its original couldn't be moved to where it'd be kept, or null.</summary>
    public static string WhyNotKeep(string file, string folder) => null;
    /// <summary>The new file is as old as the original, and the same people's. (On Windows, who may use it is its folder's to say.)</summary>
    public static void SameOrigin(string from, string to) => File.SetCreationTimeUtc(to, File.GetCreationTimeUtc(from));
}

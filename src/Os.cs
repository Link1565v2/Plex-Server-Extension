using System.Runtime.InteropServices;

namespace PlexBackupApp;

/// <summary>What the shared code asks of Windows. The Linux version has its own of this file (linux\Os.cs) with the same
/// names, and of Plex.cs, KeepAlive.cs and StormAmp.cs.</summary>
public static partial class Os
{
    public const string SqliteDll = "winsqlite3.dll";
    public const string Here = "this PC", PathExample = @"D:\Backups\Plex or \\nas\backups\plex";
    public const StringComparison Names = StringComparison.OrdinalIgnoreCase;       // how file names are compared

    /// <summary>The language Windows itself is shown in.</summary>
    public static string Language => Env.Language ?? System.Globalization.CultureInfo.CurrentUICulture.Name;
    public const string LanguageOf = "Windows";
    public static string LanguageName(string code) { try { return System.Globalization.CultureInfo.GetCultureInfo(code).EnglishName; } catch (System.Globalization.CultureNotFoundException) { return code; } }

    /// <summary>Whose a backup is.</summary>
    public static string Computer => Environment.MachineName;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDiskFreeSpaceEx(string dir, out ulong free, out ulong total, out ulong totalFree);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Null when it can't be told.</summary>
    public static (long free, long total)? Space(string folder) => GetDiskFreeSpaceEx(folder, out ulong free, out ulong total, out _) ? ((long)free, (long)total) : null;
    public static string DriveOf(string folder) => Path.GetPathRoot(folder);
    public static bool DiskFull(Exception e) => (e.HResult & 0xFFFF) is 112 or 39;

    /// <summary>For the thread it's called on.</summary>
    public static void StayAwake(bool yes) => SetThreadExecutionState(yes ? 0x80000001 : 0x80000000);

    /// <summary>Anything else against a folder for backups that can be written to.</summary>
    public static string WhyNotFolder(string folder) => null;

    /// <summary>A file that can be copied (Linux has other things among them).</summary>
    public static bool Ordinary(string file) => true;

    /// <summary>Who may read a copy: on Windows, whoever its folder says.</summary>
    public static void SameAccess(string from, string to) { }

    public static void CopyDatabase(string from, string to, Action<long> copied, CancellationToken ct) => Sqlite.Snapshot(from, to, copied, ct);
}

using System.Diagnostics;
using PlexBackupApp;

// On Linux, not as root, in an empty folder:   LinuxTests <folder> [files|languages|stereo]
// With "owner <film>" it does that one film, which is somebody else's, in a folder this user may write in.
static partial class Tests
{
    static int bad;
    static void Check(string what, bool ok, string more = "") { Console.WriteLine($"{(ok ? "  ok  " : " FAIL ")} {what}{(ok || more == "" ? "" : "  -> " + more)}"); if (!ok) bad++; }

    static int Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]), what = args.ElementAtOrDefault(1);
        Directory.CreateDirectory(root);
        Env.Data = Path.Combine(root, "app");
        Env.PlexData = Path.Combine(root, "plex");
        Directory.CreateDirectory(Env.PlexData);
        File.WriteAllText(Path.Combine(Env.PlexData, "Preferences.xml"), "<Preferences PlexOnlineToken=\"not-a-real-token\"/>");
        if (what == "owner")
        {
            string film = args[2];
            Os.Media = () => new[] { Path.GetDirectoryName(film) };
            try { Console.WriteLine(Stereo.Do(film, "Film", new StereoSettings(), Stereo.FindTools(""), 7, (_, _) => { }, CancellationToken.None) ? "done" : "skipped"); }
            catch (BackupException e) { Console.WriteLine(e.GetType().Name + ": " + e.Message); }
            return 0;
        }
        Os.Media = () => new[] { root };
        Stereo.KeptBase = Path.Combine(root, "top of the drive");
        try
        {
            if (what is null or "files") Files_(Path.Combine(root, "files"));
            if (what is null or "languages") LanguageTests(Path.Combine(root, "languages"));
            if (what is null or "stereo") StereoTests(Path.Combine(root, "stereo"), null);
        }
        catch (Exception e) { Console.WriteLine(e); bad++; }
        Console.WriteLine(bad == 0 ? "All passed" : $"{bad} FAILED");
        return bad == 0 ? 0 : 1;
    }

    static void Files_(string root)
    {
        Console.WriteLine("Linux's own file handling");
        Check("a folder of Windows' is told, however it's typed", SetupHelper.WindowsPath(@" d:\Backups\Plex\ ") == @"D:\Backups\Plex" && SetupHelper.WindowsPath("D:/Backups//Plex") == @"D:\Backups\Plex" && SetupHelper.WindowsPath("/mnt/d/x") == null && SetupHelper.WindowsPath("D:") == null && SetupHelper.WindowsPath(null) == null);
        Check("...and shown so where Docker says it its own way", SetupHelper.Shown("/run/desktop/mnt/host/c/My Films") == @"C:\My Films" && SetupHelper.Shown("/host_mnt/e") == @"E:\" && SetupHelper.Shown("/srv/films") == "/srv/films" && SetupHelper.Shown("/run/desktop/mnt/host/wsl/x") == "/run/desktop/mnt/host/wsl/x");
        Check("...and can be said each way to Docker", SetupHelper.Ways("D:/My Films/a").SequenceEqual(new[] { @"D:\My Films\a", "/run/desktop/mnt/host/d/My Films/a", "/host_mnt/d/My Films/a" }) && SetupHelper.Ways("/srv/x").SequenceEqual(new[] { "/srv/x" }));
        string lib = Path.Combine(root, "films"), film = Path.Combine(lib, "a", "Film.mkv"), other = Path.Combine(root, "other");
        Directory.CreateDirectory(Path.GetDirectoryName(film)); Directory.CreateDirectory(other);
        File.WriteAllText(film, "x"); File.WriteAllText(Path.Combine(other, "x.mkv"), "x");
        var media = Os.Media;
        Os.Media = () => new[] { lib };
        try
        {
            Check("a film in a folder that was picked may be changed", Os.WhyNotChange(film) == null, Os.WhyNotChange(film));
            Check("...and one anywhere else may not", Os.WhyNotChange(Path.Combine(other, "x.mkv"))?.Contains("hasn't been given") == true);
            Check("...nor in a folder that only begins with the same letters", Os.WhyNotChange(Path.Combine(lib + "2", "x.mkv")) != null);
            string through = Path.Combine(lib, "through"), alone = Path.Combine(lib, "Alone.mkv");
            Directory.CreateSymbolicLink(through, other); File.CreateSymbolicLink(alone, film);
            Check("...nor through a link that leads out of it", Os.WhyNotChange(Path.Combine(through, "x.mkv"))?.Contains("hasn't been given") == true);
            Check("a film that's only a link is left alone", Os.WhyNotChange(alone)?.Contains("a link") == true);
            string into = Path.Combine(root, "into"); Directory.CreateSymbolicLink(into, lib);
            Check("a link that leads into it is fine, and originals go to the real folder's top", Os.WhyNotChange(Path.Combine(into, "a", "Film.mkv")) == null && Stereo.DriveTop(Path.Combine(into, "a", "Film.mkv")) == Os.Real(lib), Stereo.DriveTop(Path.Combine(into, "a", "Film.mkv")));
            File.SetUnixFileMode(Path.GetDirectoryName(film), UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Check("a folder that can't be written in is said", Os.WhyNotChange(film)?.Contains("isn't allowed to write") == true);
            File.SetUnixFileMode(Path.GetDirectoryName(film), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Check("originals can be moved within a disk", Os.WhyNotKeep(film, other) == null && Directory.GetFiles(other).Length == 1 && Directory.GetFiles(Path.GetDirectoryName(film)).Length == 1);
            Check("...and not to another", Os.WhyNotKeep(film, "/dev/shm")?.Contains("another disk") == true && !Directory.GetFiles("/dev/shm", ".stormkeeper*").Any(), Os.WhyNotKeep(film, "/dev/shm"));
            File.SetUnixFileMode(film, UnixFileMode.UserRead | UnixFileMode.GroupRead);
            bool ro = Os.ReadOnly(film); File.SetUnixFileMode(film, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Check("a read-only file is told", ro && !Os.ReadOnly(film));
            Check("trying whose a new file would be leaves nothing behind", Os.WhyNotChange(film) == null && Directory.GetFiles(Path.GetDirectoryName(film)).Length == 1);
            string shut = Path.Combine(root, "shut"); Directory.CreateDirectory(shut); File.SetUnixFileMode(shut, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Check("a folder that originals can't go in is said for what it is", Os.WhyNotKeep(film, shut) is string w && !w.Contains("another disk") && w.Contains("ermission"), Os.WhyNotKeep(film, shut));
            // (needs setfacl)
            if (File.Exists("/usr/bin/setfacl"))
            {
                File.SetUnixFileMode(film, UnixFileMode.UserRead | UnixFileMode.GroupRead);
                Process.Start("setfacl", new[] { "-m", "u:12345:rw", film }).WaitForExit();
                bool named = Os.ReadOnly(film); Process.Start("setfacl", new[] { "-m", "g::rw", film }).WaitForExit();
                Check("...also when somebody has leave by name, but not when its group has", named && !Os.ReadOnly(film));
                Process.Start("setfacl", new[] { "-b", film }).WaitForExit(); File.SetUnixFileMode(film, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            else Console.WriteLine("  --   setfacl isn't here, so access lists weren't tried");
            string away = Path.Combine(root, "away");
            Check("a chosen folder that's away doesn't stop the settings being saved, but can't be added", StereoWeb.Refused(new() { away }, new() { away }) == null && StereoWeb.Refused(new() { away }, new())?.Contains("isn't there") == true);
        }
        finally { Os.Media = media; }
        using (var p = Process.Start(new ProcessStartInfo("cat", "/dev/zero") { RedirectStandardOutput = true }))
        {
            ulong? a = Os.Moved(p); p.StandardOutput.BaseStream.ReadExactly(new byte[1 << 20]); Thread.Sleep(50); ulong? b = Os.Moved(p); Thread.Sleep(300); ulong? c = Os.Moved(p); Thread.Sleep(300); ulong? d = Os.Moved(p);
            p.Kill();
            Check("a program that's working is told from one that's stuck", b > a && c == d, $"{a} {b} {c} {d}");
        }
        string conf = Path.Combine(root, "locale");
        void Locale(string text, string want) { File.WriteAllText(conf, text); string is_ = Os.Locale(Os.FromFiles(Path.Combine(root, "none"), conf)); Check($"the machine's language from \"{text.Replace("\n", " ")}\": {want}", is_ == want, is_); }
        Locale("LANG=\"fr_CA.UTF-8\"\nLC_TIME=de_DE.UTF-8\n", "fr_CA.UTF-8"); Locale("#LANG=x\nLANG=de_DE.UTF-8", "de_DE.UTF-8"); Locale("LANG=en_GB.UTF-8\nLC_MESSAGES=es_MX.UTF-8", "es_MX.UTF-8"); Locale("LANG=C.UTF-8\n", ""); Locale("", ""); Locale("LANG=POSIX", "");
    }
}

namespace PlexBackupApp
{
    // (what the page's code asks of the real one)
    static class Program { public const string Version = "test"; }
}

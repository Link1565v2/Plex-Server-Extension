using System.Diagnostics;
using System.Net;
using System.Text;
using PlexBackupApp;

// Adding stereo tracks, on films made here by ffmpeg (nothing real). With a folder of copies as a third argument, each of
// those is done too (the copies, in place).
static partial class Tests
{
    static string tools;
    // (linux\tests runs these too)
    static readonly bool OnWindows = OperatingSystem.IsWindows();
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint GetFileAttributes(string file);
    static bool Missing(string file) => OnWindows ? GetFileAttributes(file) == uint.MaxValue : !File.Exists(file);
    static void FF(params string[] a)
    {
        var psi = new ProcessStartInfo(Path.Combine(tools, Os.Program("ffmpeg"))) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var x in new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-y" }.Concat(a)) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi);
        string e = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception("making a test film: " + e);
    }

    static void StereoTests(string root, string copies)
    {
        Console.WriteLine("Stereo sound");
        tools = Stereo.FindTools("");
        Check("ffmpeg is found by itself", tools != null);
        if (tools == null) return;
        Check("a chosen folder without it isn't used", Stereo.FindTools(root) == null);
        string dir = Path.Combine(root, "films");
        string F(string n) => Path.Combine(dir, n);
        Directory.CreateDirectory(dir);
        var none = CancellationToken.None;
        var s = new StereoSettings();
        void P(double share, string doing) { }
        string T(string n) => Path.Combine(root, n);
        string Why(string f, StereoSettings with = null, int keep = 0, CancellationToken ct = default) { try { return Stereo.Do(f, Path.GetFileName(f), with ?? s, tools, keep, P, ct) ? "done" : "skipped: " + Stereo.Records().First(r => r.file == f).r.Why; } catch (BackupException e) { return (e is LaterException ? "later: " : "failed: ") + e.Message; } catch (OperationCanceledException) { return "cancelled"; } }
        string[] Left() => Directory.GetFiles(dir).Where(f => f.Contains(".stereo-")).ToArray();
        bool Tidy() => Left().Length == 0 && Directory.GetFiles(Env.Data, "stereo-*-*").Length == 0;

        File.WriteAllText(T("s.srt"), "1\n00:00:01,000 --> 00:00:03,000\nHello\n\n2\n00:00:20,000 --> 00:00:22,000\nBye\n");
        File.WriteAllText(T("c.txt"), ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=10000\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=10000\nEND=30000\ntitle=Two\n");
        File.WriteAllText(T("font.ttf"), "not really a font");
        const string sound = "sine=440:duration=30:sample_rate=48000,volume=0.05[c];sine=200:duration=30:sample_rate=48000,volume=0.8[n];[n]asplit=5[a][b][d][e][f];[a][b][c][d][e][f]join=inputs=6:channel_layout=5.1:map=0.0-FL|1.0-FR|2.0-FC|3.0-LFE|4.0-BL|5.0-BR";
        string[] pic = { "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24:duration=30" };
        string[] snd = { "-f", "lavfi", "-i", sound };
        FF(pic.Concat(snd).Concat(new[] { "-f", "lavfi", "-i", "sine=600:duration=30", "-i", T("s.srt"), "-i", T("c.txt"), "-attach", T("font.ttf"), "-metadata:s:t", "mimetype=application/x-truetype-font",
            "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:s", "-map_metadata", "4", "-map_chapters", "4", "-c:v", "libx264", "-bf", "2", "-c:a:0", "ac3", "-c:a:1", "aac", "-c:s", "srt",
            "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=eng", "-metadata:s:a:1", "title=Director's commentary", "-disposition:a:0", "default", "-disposition:a:1", "comment", F("Everything.mkv") }).ToArray());
        FF(new[] { "-f", "lavfi", "-i", "testsrc=size=100x100:rate=1:duration=1", "-frames:v", "1", T("cover.jpg") });
        FF(pic.Concat(snd).Concat(new[] { "-i", T("s.srt"), "-i", T("cover.jpg"), "-i", T("c.txt"), "-map", "0:v", "-map", "1:a", "-map", "2:s", "-map", "3:v", "-map_chapters", "4", "-c:v:0", "libx265", "-x265-params", "log-level=none", "-tag:v:0", "hvc1", "-c:v:1", "copy", "-disposition:v:1", "attached_pic", "-c:a", "aac", "-c:s", "mov_text", F("Film é 日本.mp4") }).ToArray());
        FF(pic.Concat(snd).Concat(new[] { "-c:v", "mpeg4", "-bf", "2", "-c:a", "ac3", F("Old.avi") }).ToArray());
        FF(pic.Concat(snd).Concat(new[] { "-c:v", "libx264", "-ac", "2", "-c:a", "aac", F("Plain.mkv") }).ToArray());

        // ---- the everything film, keeping the original
        string all = F("Everything.mkv");
        long size = new FileInfo(all).Length;
        var born = File.GetCreationTimeUtc(all);
        var a = Stereo.Probe(tools, all, none);
        string got = Why(all, null, 7);
        Check("MKV: done", got == "done", got);
        var b = Stereo.Probe(tools, all, none);
        var au = b.Of("audio");
        Check("...the new track's first, and plays by default", au.Count == 3 && au[0].Title == Stereo.TrackTitle && au[0].Default && au[0].Channels == 2 && !au[1].Default);
        Check("...the surround track and the commentary are still there", au[1].Codec == "ac3" && au[1].Channels == 6 && au[2].Comment && au[2].Title == "Director's commentary" && au[0].Language == "eng");
        Check("...subtitles, font and chapters too", b.Of("subtitle").Count == 1 && b.Of("attachment").Count == 1 && b.Chapters == 2 && a.Chapters == 2);
        Check("...same creation date, nothing left about", (!OnWindows || File.GetCreationTimeUtc(all) == born) && Tidy());
        var rec = Stereo.Records().First(r => r.file == all).r;
        string kept = rec.Kept;
        Check("...the original's kept", rec.Result == "done" && new FileInfo(kept).Length == size && kept.Contains(Stereo.KeptFolder));
        Check("...and it isn't wanted again", !Stereo.Wanted(all, "2e") && Why(all).StartsWith("skipped") && Stereo.Records().First(r => r.file == all).r.Result == "done");
        double Loud(string f, string map) { var psi = new ProcessStartInfo(Path.Combine(tools, Os.Program("ffmpeg"))) { UseShellExecute = false, RedirectStandardError = true }; foreach (var x in new[] { "-hide_banner", "-nostdin", "-i", f, "-map", map, "-af", "aformat=channel_layouts=stereo,bandpass=f=440:width_type=h:w=20,volumedetect", "-f", "null", "-" }) psi.ArgumentList.Add(x); using var q = Process.Start(psi); string e = q.StandardError.ReadToEnd(); q.WaitForExit(); var m = System.Text.RegularExpressions.Regex.Match(e, @"mean_volume: (-?[\d.]+)"); return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture); }
        double voice = Loud(all, "0:a:0"), plain = Loud(all, "0:a:1");
        Check($"...the voice is louder than in an ordinary mixdown ({plain:0.0} to {voice:0.0} dB)", voice > plain + 2);
        Stereo.Forget();
        Check("...all that's remembered after a restart", !Stereo.Wanted(all, "2e") && Stereo.Records().First(r => r.file == all).r.Kept == kept);
        Stereo.PutBack(all);
        Check("put back: the very original", new FileInfo(all).Length == size && Stereo.Probe(tools, all, none).Of("audio").Count == 2 && !File.Exists(kept) && Tidy());
        Check("...and it's not done again by itself", !Stereo.Wanted(all, "2e"));

        // ---- other types
        string mp4 = F("Film é 日本.mp4");
        got = Why(mp4);
        b = Stereo.Probe(tools, mp4, none);
        Check("MP4: done, and still an MP4", got == "done" && File.Exists(mp4) && b.Of("audio").Count == 2 && b.Of("audio")[0].Channels == 2 && b.Of("audio")[1].Channels == 6, got);
        Check("...with its subtitles, cover and chapters", b.Of("subtitle").Count == 1 && b.Of("video").Count == 2 && b.Chapters == 2);
        Check("...no original kept when that's 0 days, nothing left about", Stereo.Records().First(r => r.file == mp4).r.Kept == null && Tidy());
        string avi = F("Old.avi"), now = F("Old.mkv");
        size = new FileInfo(avi).Length;
        got = Why(avi, null, 7);
        Check("AVI: left alone unless asked for", got.StartsWith("skipped") && File.Exists(avi) && !File.Exists(now) && !Stereo.Wanted(avi, "2e") && Stereo.Wanted(avi, "2ec"), got);
        var conv = new StereoSettings { Convert = true };
        got = Why(avi, conv, 7);
        Check("AVI: done, and an MKV now", got == "done" && !File.Exists(avi) && File.Exists(now) && Stereo.Probe(tools, now, none).Of("audio").Count == 2, got);
        Check("...not wanted again", File.Exists(now) && !Stereo.Wanted(now, conv.Rule));
        if (File.Exists(now)) { Stereo.PutBack(now); Check("...put back: the AVI again, and no MKV", File.Exists(avi) && new FileInfo(avi).Length == size && !File.Exists(now) && !Stereo.Wanted(avi, "2e") && Tidy()); }
        File.WriteAllText(now, "somebody else's");
        Check("...left alone when there's an MKV of that name", Why(avi, conv).StartsWith("failed: It has to become") && File.ReadAllText(now) == "somebody else's" && File.Exists(avi));
        Check("stereo already: skipped", Why(F("Plain.mkv")) == "skipped: Its sound is already stereo" && !Stereo.Wanted(F("Plain.mkv"), "2e"));

        // ---- not first
        string second = F("Second.mkv");
        File.Copy(all, second);
        got = Why(second, new StereoSettings { First = false, Level = 0.707 });
        au = Stereo.Probe(tools, second, none).Of("audio");
        Check("as the last track, the surround one still plays first", got == "done" && au.Count == 3 && au[0].Default && au[0].Channels == 6 && !au[2].Default && au[2].Title == Stereo.TrackTitle, got);

        // ---- two languages
        void Two(string to, string jpn, string eng, params string[] more) => FF(pic.Concat(snd).Concat(new[] { "-map", "0:v", "-map", "1:a", "-map", "1:a", "-c:v", "libx264", "-c:a", "ac3", "-ac:a:0", jpn, "-ac:a:1", eng, "-metadata:s:a:0", "language=jpn", "-metadata:s:a:1", "language=eng", "-disposition:a:0", "default", "-disposition:a:1", "0" }).Concat(more).Append(to).ToArray());
        string Say(string f) => string.Join(" ", Stereo.Probe(tools, f, none).Of("audio").Select(t => $"{t.Language}{t.Channels}{(t.Title == Stereo.TrackTitle ? "new" : "")}{(t.Default ? "*" : "")}"));
        var asIs = new StereoSettings { English = false };
        foreach (var ext in new[] { "mkv", "mp4" })
        {
            void Case(string what, string j, string e, StereoSettings with, string want)
            {
                string f = F($"Two.{ext}");
                Two(f, j, e);
                string how = Why(f, with) + ", " + Say(f);
                Check($"{ext}: {what}", how == want, how);
                string again = Why(f, with) + ", " + Say(f);
                Check($"{ext}: ...and once is enough", again.StartsWith("skipped") && again.EndsWith(want[want.IndexOf(", ")..]) && !Stereo.Wanted(f, with.Rule) && Tidy(), again);
                File.Delete(f);
            }
            Case("Japanese stereo, English surround: English gets one, and is first", "2", "6", s, "done, eng2new* jpn2 eng6");
            Case("both in surround: one each, English first", "6", "6", s, "done, eng2new* jpn2new jpn6 eng6");
            Case("both in stereo: only put in order", "2", "2", new StereoSettings { Reorder = true }, "done, eng2* jpn2");
            Case("Japanese surround, English stereo: one for Japanese, English first", "6", "2", s, "done, eng2* jpn2new jpn6");
            Case("new tracks last: the surround English is first", "2", "6", new StereoSettings { First = false }, "done, eng6* jpn2 eng2new");
            Case("English first turned off: Japanese stays first", "2", "6", asIs, "done, jpn2* eng2new eng6");
            Case("...and with both in surround", "6", "6", asIs, "done, jpn2new* jpn6 eng2new eng6");
        }
        string both2 = F("Both stereo.mkv");
        Two(both2, "2", "2");
        Check("both in stereo: left alone unless asked for", Why(both2).StartsWith("skipped") && Say(both2) == "jpn2* eng2" && Stereo.Wanted(both2, new StereoSettings { Reorder = true }.Rule));
        string behind = F("Behind.mkv");
        Two(behind, "2", "6", "-map", "1:a", "-ac:a:2", "2", "-metadata:s:a:2", "language=eng", "-disposition:a:2", "0");
        got = Why(behind) + ", " + Say(behind);
        Check("English stereo after English surround: put first", got == "done, eng2* jpn2 eng6", got);
        Check("...and once is enough", Why(behind).StartsWith("skipped"));

        // ---- several English dubs: the first stays the one that plays
        void Dubs(string what, string want, params (string lang, int ch, string title)[] tracks)
        {
            var m = new Stereo.Media { Tracks = tracks.Select((t, i) => new Stereo.Track { Kind = "audio", Language = t.lang, Channels = t.ch, Title = t.title, Default = i == 0 }).Prepend(new Stereo.Track { Kind = "video" }).ToList() };
            var (plan, not) = Stereo.Think(m, s);
            string is_ = plan == null ? not : string.Join(" ", plan.Tracks.Select(t => $"{t.from}{(t.made ? "new" : "")}{(t.mark ? "*" : "")}"));
            Check("dubs: " + what, is_ == want, is_);
        }
        var jp = ("jpn", 2, "2018 2.0 Toei Remaster Blu-Ray [Team-Mirolo]");
        var kikuchi = ("eng", 6, "2008 5.1 FUNi Remastered Dub (Kikuchi Score) [Deli]");
        Dubs("another in stereo isn't put before the first, which gets a new track", "1new* 0 1 2 3", jp, kikuchi, ("eng", 2, "1998 2.0 Pioneer/Ocean Dub LD [ZeroCool/ergiman]"), ("eng", 2, "1999 2.0 Speedy Dub [iKaos]"));
        Dubs("the same one with other music is another", "1new* 0 1 2", jp, kikuchi, ("eng", 2, "2008 2.0 FUNi Remastered Dub (Kelly/Baylor/Akin Score) [iKaos]"));
        Dubs("the first one's own stereo track is put first", "3* 0 1 2", jp, ("eng", 6, "2002 5.1 FUNi Original Dub [JySzE]"), ("eng", 2, "2001 2.0 Speedy Dub [iKaos]"), ("eng", 2, "2002 2.0 FUNi Original Dub [ZeroCool]"));
        Dubs("the first already plays: it gets one", "0new* 0 1 2", kikuchi, jp, ("eng", 2, "2001 2.0 Speedy Dub [iKaos]"));
        Dubs("...and once is enough", "It already has the stereo track", ("eng", 2, Stereo.TrackTitle), kikuchi, jp, ("eng", 2, "2001 2.0 Speedy Dub [iKaos]"));
        Dubs("the first is in stereo: left alone", "Its sound is already stereo", jp, ("eng", 2, "1999 2.0 FUNi DVD Original Dub [Krycek7o2]"), ("eng", 2, "2001 2.0 Speedy Dub [iKaos]"));
        Dubs("titles that don't name dubs: as ever", "2* 0 1", jp, ("eng", 6, "Surround"), ("eng", 2, "Stereo"));
        Dubs("only one of them's named as a dub: as ever", "2* 0 1", jp, ("eng", 6, "English Dub 5.1"), ("eng", 2, "Stereo"));

        // ---- subtitles
        string srt = Path.Combine(dir, "words.srt");
        File.WriteAllText(srt, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        string SubsOf(string f) => string.Join(" ", Stereo.Probe(tools, f, none).Of("subtitle").Select(t => $"{t.Language}:{t.Title}{(t.Forced ? "!" : "")}{(t.Default ? "*" : "")}"));
        void Subs(string what, string audio, (string lang, string title, string flags)[] subs, string want)
        {
            string f = F("Subs.mkv");
            var a = pic.Concat(snd).Concat(new[] { "-i", srt, "-map", "0:v", "-map", "1:a" }).Concat(subs.SelectMany(_ => new[] { "-map", "2:s" })).Concat(new[] { "-c:v", "libx264", "-c:a", "ac3", "-ac", "6", "-c:s", "srt", "-default_mode", "passthrough", "-metadata:s:a:0", "language=" + audio }).ToList();
            for (int i = 0; i < subs.Length; i++) a.AddRange(new[] { $"-metadata:s:s:{i}", "language=" + subs[i].lang, $"-metadata:s:s:{i}", "title=" + subs[i].title, $"-disposition:s:{i}", subs[i].flags });
            FF(a.Append(f).ToArray());
            string how = Why(f) + ", " + SubsOf(f);
            Check("subtitles: " + what, how == "done, " + want, how);
            File.Delete(f);
        }
        Subs("English sound, full on: turned off", "eng", new[] { ("eng", "Full", "default"), ("fre", "", "0") }, "eng:Full fre:");
        Subs("English sound: the forced ones come on", "eng", new[] { ("eng", "SDH", "default"), ("eng", "", "forced") }, "eng:SDH eng:!*");
        Subs("English sound: those called signs come on", "eng", new[] { ("eng", "Full Subtitles", "default"), ("eng", "Signs & Songs", "0") }, "eng:Full Subtitles eng:Signs & Songs*");
        Subs("...but not full ones that say signs as well", "eng", new[] { ("eng", "Full + Signs", "default") }, "eng:Full + Signs");
        Subs("...forced in another language isn't it", "eng", new[] { ("fre", "", "default+forced"), ("eng", "Full", "0") }, "fre:! eng:Full");
        Subs("no English sound: the full ones, not the signs", "jpn", new[] { ("eng", "Signs & Songs", "default"), ("eng", "SDH", "0"), ("eng", "Dialogue", "0") }, "eng:Signs & Songs eng:SDH eng:Dialogue*");
        Subs("no English sound, only forced ones: left as they are", "jpn", new[] { ("eng", "", "default+forced") }, "eng:!*");
        Subs("sound that doesn't say its language: left as they are", "und", new[] { ("eng", "Full", "default") }, "eng:Full*");

        string two = F("Both marked.mkv");
        Two(two, "2", "6", "-disposition:a:1", "default");
        got = Why(two) + ", " + Say(two);
        Check("both marked as default: only English is after", got == "done, eng2new* jpn2 eng6", got);
        string talk = F("Talk.mkv");
        Two(talk, "2", "6", "-map", "1:a", "-ac:a:2", "2", "-metadata:s:a:2", "language=eng", "-disposition:a:2", "comment");
        got = Why(talk) + ", " + Say(talk);
        Check("an English commentary isn't the English", got == "done, eng2new* jpn2 eng6 eng2", got);
        string nones = F("None.mkv");
        Two(nones, "2", "6", "-metadata:s:a:1", "language=fre");
        Check("no English: nothing's done", Why(nones).StartsWith("skipped"));
        string untold = F("Untold.mkv");
        Two(untold, "2", "2", "-metadata:s:a:0", "language=");
        Check("a first track that doesn't say its language stays first", Why(untold).StartsWith("skipped"));

        // ---- done one way, then the choice changed: the very original is the one that's kept
        string turn = F("Turn.mkv");
        Two(turn, "2", "6");
        size = new FileInfo(turn).Length;
        Why(turn, asIs, 7);
        kept = Stereo.Records().First(r => r.file == turn).r.Kept;
        Check("English first turned on after: wanted again", Stereo.Wanted(turn, s.Rule) && !Stereo.Wanted(turn, asIs.Rule));
        got = Why(turn, new StereoSettings { Reorder = true }, 7) + ", " + Say(turn);
        rec = Stereo.Records().First(r => r.file == turn).r;
        Check("...put in order, with no second new track", got == "done, eng2new* jpn2 eng6", got);
        Check("...and the very original's still the one kept", rec.Kept == kept && new FileInfo(kept).Length == size && Tidy());
        Stereo.PutBack(turn);
        Check("...and put back", new FileInfo(turn).Length == size && Say(turn) == "jpn2* eng6");

        // ---- things going wrong
        string one = F("One.mkv");
        File.Copy(all, one);
        byte[] whole = File.ReadAllBytes(one);
        bool Untouched() => File.ReadAllBytes(one).SequenceEqual(whole) && Tidy();
        using (var c = new CancellationTokenSource()) { c.CancelAfter(350); got = Why(one, null, 7, c.Token); }
        Check("cancelled: the film's as it was", got == "cancelled" && Untouched(), got);
        // (Linux lets a file be replaced while it's being read: the reader keeps the old one)
        if (OnWindows)
        {
            using (new FileStream(one, FileMode.Open, FileAccess.Read, FileShare.Read)) got = Why(one, null, 7);
            Check("in use: left for later", got.StartsWith("later") && Untouched() && Stereo.Wanted(one, "2e"), got);
        }
        File.SetAttributes(one, FileAttributes.ReadOnly);
        got = Why(one);
        File.SetAttributes(one, FileAttributes.Normal);
        Check("read-only: left alone, and not counted against it", got.StartsWith("later") && Untouched() && Stereo.Wanted(one, "2e"), got);
        string cut = F("Cut.mkv");
        File.WriteAllBytes(cut, whole[..(whole.Length / 2)]);
        got = Why(cut);
        Check("half a film: not used", got.StartsWith("failed") && new FileInfo(cut).Length == whole.Length / 2 && Tidy(), got);
        File.WriteAllText(F("Not.mkv"), "nothing like a film");
        Check("not a film at all: left alone", Why(F("Not.mkv")).StartsWith("failed"));

        // ---- the comparison itself
        string h = "0,v,MD5=1\n1,a,MD5=2\n2,a,MD5=3\n", hb = "0,v,MD5=1\n1,a,MD5=9\n2,a,MD5=2\n3,a,MD5=3\n";
        Stereo.Media A() => Stereo.Probe(tools, one, none);
        File.Copy(one, T("new.mkv"), true); Stereo.Do(T("new.mkv"), "x", s, tools, 0, P, none);
        Stereo.Media B() => Stereo.Probe(tools, T("new.mkv"), none);
        var PL = Stereo.Think(A(), s).plan;
        Check("compare: a good one passes", Stereo.Compare(A(), B(), h, hb, PL) == null, Stereo.Compare(A(), B(), h, hb, PL));
        Check("...a different picture doesn't", Stereo.Compare(A(), B(), h, hb.Replace("v,MD5=1", "v,MD5=5"), PL) != null);
        Check("...nor different sound", Stereo.Compare(A(), B(), h, hb.Replace("MD5=3", "MD5=4"), PL) != null);
        Check("...nor a missing subtitle, or a short one, or one out of step", new Action<Stereo.Media>[] { m => m.Tracks.RemoveAll(t => t.Kind == "subtitle"), m => m.Length -= 5, m => m.Of("audio")[0].Start += 0.3, m => m.Of("audio")[0].Length -= 4, m => m.Chapters = 1 }
            .All(change => { var m = B(); change(m); return Stereo.Compare(A(), m, h, hb, PL) != null; }));

        // ---- onto the disk before it takes the original's place
        try
        {
            string flushed = null; bool still = false;
            File.Copy(one, T("flush.mkv"), true);
            long small = new FileInfo(T("flush.mkv")).Length; bool larger = false;
            Stereo.Flush = f => { Stereo.Flushed(f); flushed = f; still = new FileInfo(T("flush.mkv")).Length == small; larger = new FileInfo(f).Length > small; };
            got = Why(T("flush.mkv"));
            Check("the new file's all on the disk before it takes the film's place", got == "done" && flushed == T("flush.mkv") + ".stereo-partial" && still && larger && new FileInfo(T("flush.mkv")).Length > small, got);
            Stereo.Flush = _ => throw new IOException("the disk said no");
            foreach (int keep in new[] { 0, 7 })
            {
                got = Why(one, null, keep);
                Check($"...and if it can't be, the film's left as it was (kept {keep} days)", got.StartsWith("failed") && got.Contains("the disk said no") && Untouched() && Tidy(), got);
            }
        }
        finally { Stereo.Flush = Stereo.Flushed; }

        // ---- cut short (as by a power cut), at each point
        string keptOne = Path.Combine(Stereo.KeptBase, Stereo.KeptFolder, "test_" + Path.GetFileName(root) + "_One.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(keptOne));
        void Cut(string old) => Store.Save("stereo-now-test.json", new StereoNow { File = one, Target = one, Partial = one + ".stereo-partial", Old = old });
        Cut(keptOne); File.WriteAllText(one + ".stereo-partial", "half"); Stereo.ClearUp();
        Check("cut short while being made: the film's as it was", Untouched());
        Cut(keptOne); Os.HardLink(keptOne, one); File.WriteAllText(one + ".stereo-partial", "new"); Stereo.ClearUp();
        Check("cut short just before the new one takes its place: the film's as it was", Untouched() && !File.Exists(keptOne));
        Cut(keptOne); File.Move(one, keptOne); File.WriteAllText(one + ".stereo-partial", "new"); Stereo.ClearUp();
        Check("cut short between the two renames: the original's back", Untouched() && !File.Exists(keptOne));
        Cut(keptOne); File.Move(one, keptOne); File.WriteAllText(one, "new"); Stereo.ClearUp();
        Check("cut short just after: the new one stays, and the original's kept and known", File.ReadAllText(one) == "new" && Stereo.Records().First(r => r.file == one).r.Kept == keptOne && Tidy());
        Stereo.PutBack(one);
        Check("...so it can be put back", Untouched());

        // ---- kept originals going in time
        Why(one, null, 7);
        rec = Stereo.Records().First(r => r.file == one).r;
        Check("a kept original stays until its time's up", Stereo.DeleteOld(DateTime.Now.AddDays(6)) == 0 && File.Exists(rec.Kept));
        File.Move(one, one + "x");
        Check("...and for as long as the new film's missing", Stereo.DeleteOld(DateTime.Now.AddDays(9)) == 0 && File.Exists(rec.Kept));
        File.Move(one + "x", one);
        string k1 = rec.Kept;
        Check("...then goes", Stereo.DeleteOld(DateTime.Now.AddDays(9)) == 1 && !File.Exists(k1) && File.Exists(one));

        // ---- never missing, even for an instant
        bool over = false; int gone = 0, looks = 0;
        var eye = new Thread(() => { while (!over) { looks++; if (Missing(one)) gone++; } });
        eye.Start();
        for (int i = 0; i < 6; i++) { Why(one, new StereoSettings { First = i % 2 == 0 }, 7); File.WriteAllBytes(one, whole); }
        over = true; eye.Join();
        Check($"the film's never missing while it's swapped ({looks:N0} looks)", gone == 0 && looks > 1000, gone.ToString());
        foreach (var k in Directory.GetFiles(Path.GetDirectoryName(keptOne), "*_One.mkv")) File.Delete(k);

        // ---- the hours
        var w = new StereoSettings { From = 22 * 60, To = 6 * 60 };
        DateTime D(int hour) => new(2026, 12, 20, hour, 30, 0);
        Check("hours over midnight", w.Within(D(23)) && w.Within(D(3)) && !w.Within(D(6)) && !w.Within(D(12)) && w.NextStart(D(23)) == new DateTime(2026, 12, 21, 22, 0, 0) && s.Within(D(1)) && !s.Within(D(0)));

        // ---- a whole run, with a stand-in Plex
        FromLibrary(root, dir, s, all);

        if (copies == null) return;
        Console.WriteLine("Copies of real files");
        Parallel.ForEach(Directory.GetFiles(copies).Where(Stereo.CanDo).OrderBy(x => x), new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
        {
            var t = Stopwatch.StartNew();
            long was = new FileInfo(f).Length;
            string how = Why(f, new StereoSettings { Convert = true }), n = Stereo.TargetOf(f);
            lock (copies) Check($"{Path.GetFileName(f)} ({Text.Size(was)}, {t.Elapsed.TotalSeconds:0} s, {(new FileInfo(File.Exists(n) ? n : f).Length - was) / 1048576.0:+0.0;-0.0} MB)", how == "done", how);
        });
    }

    static void FromLibrary(string root, string dir, StereoSettings s, string film)
    {
        string lib = Path.Combine(root, "lib");
        Directory.CreateDirectory(lib);
        string[] files = Enumerable.Range(1, 4).Select(i => Path.Combine(lib, $"Film {i}.mkv")).ToArray();
        foreach (var f in files) { File.Copy(film, f); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-2)); }
        File.SetLastWriteTimeUtc(files[3], DateTime.UtcNow);
        string J(object o) => System.Text.Json.JsonSerializer.Serialize(o);
        object Film(int i, int ch) => new { ratingKey = i.ToString(), title = "Film " + i, year = 2001, type = "movie", Media = new[] { new { audioChannels = ch, Part = new[] { new { file = files[i - 1], Stream = new object[] { new { streamType = 1 }, new { streamType = 2, channels = ch, languageTag = "en", @default = true } } } } } } };
        var looked = new List<string>();
        int asked = 0; bool early = false;
        using var web = new HttpListener();
        web.Prefixes.Add("http://localhost:18734/");
        web.Start();
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var c = web.GetContext();
                    string q = c.Request.Url.AbsolutePath;
                    object o = new { };
                    if (q == "/library/sections") { asked++; o = new { Directory = new[] { new { key = "1", type = "movie", title = "Films", refreshing = asked == 2 }, new { key = "2", type = "movie", title = "Skipped", refreshing = false }, new { key = "3", type = "artist", title = "Music", refreshing = false } } }; if (asked == 2) early = Stereo.Probe(tools, files[0], CancellationToken.None).Of("audio").Count == 2; }
                    else if (q == "/library/sections/1/all") o = new { totalSize = 4, Metadata = new[] { Film(1, 6), Film(2, 6), Film(3, 6), Film(4, 8) } };
                    else if (q == "/library/metadata/1,2,3,4" || q == "/library/metadata/2,3,4") o = new { totalSize = 4, Metadata = new[] { Film(1, 6), Film(2, 6), Film(3, 6), Film(4, 8) } };
                    else if (q == "/status/sessions") o = new { Metadata = new[] { new { ratingKey = "2", type = "movie" } } };
                    else if (q == "/library/metadata/2") o = new { Metadata = new[] { Film(2, 6) } };
                    else if (q.EndsWith("/refresh")) lock (looked) looked.Add(c.Request.QueryString["path"]);
                    else if (q.Contains("/2/")) throw new Exception("asked about a library that's skipped");
                    var bytes = Encoding.UTF8.GetBytes(J(new { MediaContainer = o }));
                    c.Response.OutputStream.Write(bytes);
                    c.Response.Close();
                }
            }
            catch (HttpListenerException) { }
        }) { IsBackground = true }.Start();
        string url = Env.PlexUrl;
        Env.PlexUrl = "http://localhost:18734";
        try
        {
            var with = new StereoSettings { Skip = { "2" }, KeepDays = 0, AtOnce = 1 };
            bool Has(int i) => Stereo.Probe(tools, files[i - 1], CancellationToken.None).Of("audio").Count == 3;
            int n = 0;
            var r = Stereo.RunAll(with, () => n++ == 1, new Progress(), CancellationToken.None);
            Check("a run stops between files when its time's up", r.done == 1 && Has(1) && !Has(3), r.ToString());
            Check("...and waits for Plex to finish a scan before swapping", early && asked == 3, $"{early} {asked}");
            r = Stereo.RunAll(with, () => false, new Progress(), CancellationToken.None);
            Check("...and goes on from there next time", r.done == 1 && r.failed == 0 && Has(3), r.ToString());
            Check("...leaving one being watched, and one that's only just arrived", !Has(2) && !Has(4) && r.left == 2, r.ToString());
            Check("...and has Plex look at the folder", looked.Count == 2 && looked[0] == lib);
            // (all afresh, three at once)
            foreach (var f in files) { File.Copy(film, f, true); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-3)); }
            with.AtOnce = 3;
            var pr = new Progress();
            r = Stereo.RunAll(with, () => false, pr, CancellationToken.None);
            Check("three at once", r.done == 3 && r.failed == 0 && Has(1) && Has(3) && Has(4) && !Has(2) && pr.Done == 4000 && Directory.GetFiles(lib).Length == 4 && Directory.GetFiles(Env.Data, "stereo-*-*").Length == 0, r.ToString());
            foreach (var f in files) { File.Copy(film, f, true); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-4)); }
            using (var c = new CancellationTokenSource(900))
                try { Stereo.RunAll(with, () => false, pr, c.Token); Check("cancelling three at once", false, "not cancelled"); }
                catch (OperationCanceledException) { Check("cancelling three at once: all as they were", files.All(f => new FileInfo(f).Length == new FileInfo(film).Length) && Directory.GetFiles(lib).Length == 4 && Directory.GetFiles(Env.Data, "stereo-*-*").Length == 0); }
            foreach (var f in files) { File.WriteAllText(f, "not a film"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-5)); }
            r = Stereo.RunAll(with, () => false, pr, CancellationToken.None);
            Check("bad ones are counted, and left alone", r.done == 0 && r.failed == 3 && File.ReadAllText(files[0]) == "not a film", r.ToString());
        }
        finally { Env.PlexUrl = url; }
    }
}

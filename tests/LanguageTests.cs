using System.Text;
using PlexBackupApp;

// The language Stereo Sound puts first: choosing it, telling tracks apart by it, and changing it later. On its own:
//   dotnet run --project tests -- <an empty working folder> languages
static partial class Tests
{
    static void LanguageTests(string root)
    {
        Console.WriteLine("Audio language");
        string data = Env.Data, keptBase = Stereo.KeptBase, system = Env.Language;
        Env.Data = Path.Combine(root, "app");
        Stereo.KeptBase = Path.Combine(root, "top of the drive");
        Stereo.Forget();
        Directory.CreateDirectory(Env.Data);
        try { Codes(); Defaults(); Choosing(); Changing(root); LanguageFilms(root); }
        finally { (Env.Data, Stereo.KeptBase, Env.Language) = (data, keptBase, system); Stereo.Forget(); }
    }

    static void Codes()
    {
        foreach (var (choice, codes) in new[] { ("fr", "fr fre fra FRA fr-CA fr_FR"), ("de", "de ger deu de-AT"), ("zh", "zh chi zho cmn yue zh-Hant-HK"), ("nl", "nl dut nld vls"), ("cs", "cs cze ces"), ("el", "el gre ell"), ("fa", "fa per fas"), ("ro", "ro rum ron"), ("sk", "sk slo slk"), ("ms", "ms may msa"), ("is", "is ice isl"), ("no", "no nor nob nb nn-NO"), ("fil", "fil tgl tl"), ("en", "en eng en-GB EN-us") })
            Check($"{Languages.Name(choice)}: every code for it", codes.Split(' ').All(c => Languages.Fit(choice, c, "") == 0), string.Join(" ", codes.Split(' ').Where(c => Languages.Fit(choice, c, "") != 0)));
        Check("no code belongs to two, and no choice is there twice", Languages.Choices.Select(c => c.code).Distinct().Count() == Languages.Choices.Length && Languages.Choices.Where(c => !c.code.Contains('-')).All(c => Languages.Choices.Count(d => !d.code.Contains('-') && Languages.Fit(d.code, c.code, "") >= 0) == 1));
        Check("no tag, and ones that aren't a language, suit nothing", new[] { "", null, "und", "mul", "zxx", "mis", "qaa", "-", "x" }.All(t => Languages.Choices.All(c => Languages.Fit(c.code, t, "French Latino") == -1)));
        void Fit(string choice, string tag, string title, int want) => Check($"{Languages.Name(choice)}, {tag} \"{title}\": {want}", Languages.Fit(choice, tag, title) == want, Languages.Fit(choice, tag, title).ToString());
        Fit("es-ES", "es-ES", "", 0); Fit("es-ES", "spa", "Castellano 5.1", 0); Fit("es-ES", "spa", "European Spanish", 0); Fit("es-ES", "spa", "Surround", 1); Fit("es-ES", "es-419", "", 2); Fit("es-ES", "es-MX", "", 2); Fit("es-ES", "spa", "Español Latino", 2);
        Fit("es-419", "es-MX", "", 0); Fit("es-419", "es-419", "", 0); Fit("es-419", "spa", "Latin American", 0); Fit("es-419", "spa", "Español", 1); Fit("es-419", "spa", "Latino / Castellano", 1);
        Fit("pt-BR", "por", "Brazilian Portuguese", 0); Fit("pt-BR", "por", "Português", 1); Fit("pt-BR", "pt-PT", "", 2); Fit("pt-PT", "por", "Portugal", 0); Fit("pt-PT", "pt-AO", "", 0);
        Fit("fr-CA", "fre", "VFQ", 0); Fit("fr-CA", "fra", "Québec", 0); Fit("fr-CA", "fre", "VFF 5.1", 2); Fit("fr-FR", "fra", "TrueFrench", 0); Fit("fr-FR", "fr-BE", "", 1); Fit("fr-FR", "fre", "VFI", 1);
        Fit("zh-cmn", "chi", "Mandarin", 0); Fit("zh-cmn", "zh-TW", "", 0); Fit("zh-cmn", "chi", "", 1); Fit("zh-cmn", "yue", "", -1); Fit("zh-yue", "zho", "粵語", 0); Fit("zh-yue", "zh-Hant-HK", "", 0); Fit("zh-yue", "zh-Hant", "", 1); Fit("zh-yue", "cmn", "", -1); Fit("zh", "yue", "", 0);
        Fit("nl-BE", "dut", "Vlaams", 0); Fit("nl-BE", "nl", "Nederlands", 1); Fit("nl-NL", "nl-NL", "", 0);
        Check("each kind's name, in a new track's title, is told as that kind", Languages.Choices.Where(c => c.code.Contains('-')).All(c => Languages.Fit(c.code, c.code[..2], Stereo.TrackTitle + " - " + Languages.Name(c.code)) == 0));
        Check("a choice that isn't known is English", Languages.Right("xx") == "en" && Languages.Right(null) == "en" && Languages.Fit("xx", "eng", "") == 0);
    }

    static void Defaults()
    {
        string file = Store.PathOf("settings.json");
        foreach (var (is_, want) in new[] { ("en-AU", "en"), ("en-US", "en"), ("fr-CA", "fr-CA"), ("fr-FR", "fr-FR"), ("fr-CH", "fr"), ("es-ES", "es-ES"), ("es-MX", "es-419"), ("es-US", "es-419"), ("pt-BR", "pt-BR"), ("pt-PT", "pt-PT"), ("zh-CN", "zh-cmn"), ("zh-Hans-CN", "zh-cmn"), ("zh-HK", "zh-yue"), ("de-DE", "de"), ("de-AT", "de"), ("ja-JP", "ja"), ("nb-NO", "no"), ("sr-Latn-RS", "sr"), ("nl-BE", "nl-BE"), ("fil-PH", "fil"),
            ("fr_CA.UTF-8", "fr-CA"), ("de_DE@euro", "de"), ("pt_BR.UTF-8", "pt-BR"), ("zu-ZA", "en"), ("C", "en"), ("", "en") })
        {
            Env.Language = is_;
            Check($"a new install, with the computer in \"{is_}\": {Languages.Name(want)}", Settings.Load().Stereo.Language == want, Settings.Load().Stereo.Language);
        }
        Env.Language = "zu-ZA";
        Check("one that isn't in the list is said", Languages.AboutSystem().Contains(OnWindows ? "Zulu" : "zu-ZA") && Languages.AboutSystem().Contains("isn't in this list"), Languages.AboutSystem());
        Env.Language = "fr-CA";
        Check("...and one that is", Languages.AboutSystem().Contains("set to French (Canada)"), Languages.AboutSystem());
        // what 1.15.0 wrote
        File.WriteAllText(file, """{ "Folder": "X:\\Backups", "KeepFull": 4, "Stereo": { "On": true, "From": 1380, "To": 360, "Level": 0.3, "Kbps": 256, "First": true, "Convert": false, "AtOnce": 3, "English": true, "Reorder": false, "KeepDays": 7, "Skip": [ "4" ], "FFmpeg": "" } }""");
        var old = Settings.Load();
        Check("settings from before stay English, whatever the computer's in", old.Stereo is { Language: "en", On: true, English: true, From: 1380, Redo: false } && old.Stereo.Earlier.Count == 0 && old.Stereo.Rule == "2e");
        Store.Save("settings.json", old);
        Check("...and once saved", Settings.Load().Stereo.Language == "en");
        File.WriteAllText(file, """{ "Folder": "X:\\Backups" }""");
        Check("...and those from before Stereo Sound", Settings.Load().Stereo.Language == "en");
        old.Stereo.Language = "de";
        Store.Save("settings.json", old);
        Check("a choice is kept", Settings.Load().Stereo.Language == "de" && Settings.Load().Copy().Stereo.Language == "de");
        File.Delete(file);
        Check("English's rules are what they were, so nothing's looked at again for them", new StereoSettings { Reorder = true, Convert = true }.Rule == "2eoc" && new StereoSettings { English = false }.Rule == "2");
        Check("another language's rule says which", StereoSettings.LanguageIn(new StereoSettings { Language = "es-419" }.Rule) == "es-419" && StereoSettings.LanguageIn("2eoc") == "en" && StereoSettings.LanguageIn(new StereoSettings { Language = "de", English = false }.Rule) == "de");
    }

    static string Thought(StereoSettings s, (string lang, int ch, string title)[] tracks, (string lang, string title, string flags)[] subs = null)
    {
        var m = new Stereo.Media { Tracks = tracks.Select((t, i) => new Stereo.Track { Kind = "audio", Language = t.lang, Channels = t.ch, Title = t.title, Default = i == 0 }).Prepend(new Stereo.Track { Kind = "video" })
            .Concat((subs ?? new (string, string, string)[0]).Select(x => new Stereo.Track { Kind = "subtitle", Language = x.lang, Title = x.title, Forced = x.flags.Contains('!'), Default = x.flags.Contains('*') })).ToList() };
        var (plan, not) = Stereo.Think(m, s);
        return plan == null ? not : string.Join(" ", plan.Tracks.Select(t => $"{t.from}{(t.made ? "new" : "")}{(t.mark ? "*" : "")}")) + (subs == null ? "" : $" sub {plan.Subtitle?.ToString() ?? "as is"}");
    }

    static void Choosing()
    {
        const string Already = "Its sound is already stereo", Had = "It already has the stereo track", N = Stereo.TrackTitle;
        void T(string what, string language, string want, params (string, int, string)[] tracks) { string is_ = Thought(new StereoSettings { Language = language }, tracks); Check($"{Languages.Name(language)}: {what}", is_ == want, is_); }
        foreach (var fr in new[] { "fre", "fra", "fr" }) T($"only in surround ({fr}): gets one, and is first", "fr", "1new* 0new 0 1", ("eng", 6, ""), (fr, 6, ""));
        T("English stays first where there's no French", "fr", "0new* 0 1", ("eng", 6, ""), ("jpn", 2, ""));
        T("...and nothing's done where that's stereo", "fr", Already, ("eng", 2, ""), ("jpn", 6, ""));
        T("a first track that doesn't say stays first", "fr", "0new* 0 1new 1", ("", 6, ""), ("fre", 6, ""));
        T("stereo in German after surround in German is put first", "de", "2* 0 1", ("eng", 2, ""), ("ger", 6, ""), ("deu", 2, ""));
        T("a commentary isn't it", "de", Already, ("eng", 2, ""), ("ger", 2, "Commentary"));
        // kinds
        T("the one from Spain, not the first", "es-ES", "2new* 0new 0 1 2", ("eng", 6, ""), ("spa", 6, "Latino"), ("spa", 6, "Castellano"));
        T("...by its tag", "es-ES", "2new* 0new 0 1 2", ("eng", 6, ""), ("es-419", 6, ""), ("es-ES", 6, ""));
        T("the one from Latin America", "es-419", "1new* 0new 0 1 2", ("eng", 6, ""), ("spa", 6, "Latino"), ("spa", 6, "Castellano"));
        T("of any kind: the first", "es", "1new* 0new 0 1 2", ("eng", 6, ""), ("spa", 6, "Latino"), ("spa", 6, "Castellano"));
        T("none says which: the first", "es-ES", "1new* 0new 0 1 2", ("eng", 6, ""), ("spa", 6, ""), ("spa", 6, "5.1"));
        T("one that doesn't say, before one of another kind", "es-ES", "2new* 0new 0 1 2", ("eng", 6, ""), ("spa", 6, "Latino"), ("spa", 6, "Surround"));
        T("only of another kind: still Spanish", "es-ES", "1new* 0new 0 1", ("eng", 6, ""), ("spa", 6, "Latino"));
        T("another kind first, both in stereo: put right, as Plex can't tell them apart", "es-ES", "1* 0", ("spa", 2, "Latino"), ("spa", 2, "Castellano"));
        T("...and once is enough", "es-ES", Already, ("spa", 2, "Castellano"), ("spa", 2, "Latino"));
        T("...and with a new track", "es-ES", Had, ("spa", 2, N + " - Spanish (Spain)"), ("spa", 6, "Latino"), ("spa", 6, "Castellano"));
        T("only Cantonese isn't Mandarin", "zh-cmn", "0new* 0 1", ("eng", 6, ""), ("yue", 6, ""));
        T("one that only says Chinese may be", "zh-cmn", "1new* 0new 0 1", ("eng", 6, ""), ("chi", 6, ""));
        T("France's, not Québec's", "fr-FR", "2new* 0new 0 1 2", ("eng", 6, ""), ("fre", 6, "VFQ"), ("fre", 6, "VFF"));
        // dubs
        T("several dubs: another in stereo isn't put before the first", "de", "1new* 0 1 2", ("jpn", 2, ""), ("ger", 6, "2008 5.1 Kino Dub [A]"), ("ger", 2, "1998 2.0 TV Dub [B]"));
        T("...the first one's own stereo track is", "de", "3* 0 1 2", ("jpn", 2, ""), ("ger", 6, "2008 5.1 Kino Dub [A]"), ("ger", 2, "1998 2.0 TV Dub [B]"), ("deu", 2, "2008 2.0 Kino Dub [C]"));
        T("...and once is enough", "de", Had, ("ger", 2, N), ("jpn", 2, ""), ("ger", 6, "2008 5.1 Kino Dub [A]"), ("ger", 2, "1998 2.0 TV Dub [B]"));
        T("...and among those of the chosen kind", "es-ES", "2new* 0 1 2 3", ("jpn", 2, ""), ("spa", 6, "Latino Dub"), ("spa", 6, "1990 Castellano Dub"), ("spa", 2, "2005 Castellano TV Dub"));
        // one that has a stereo track in English already
        var done = new[] { ("eng", 2, N), ("eng", 6, ""), ("fre", 6, "") };
        T("a stereo track in English already: left alone", "fr", Had, done);
        string redo = Thought(new StereoSettings { Language = "fr", Redo = true }, done);
        Check("...unless asked for: French gets one too, and is first", redo == "2new* 0 1 2", redo);
        redo = Thought(new StereoSettings { Language = "fr", Redo = true }, new[] { ("fre", 2, N), ("eng", 2, N), ("eng", 6, ""), ("fre", 6, "") });
        Check("...and once is enough", redo == Had, redo);
        redo = Thought(new StereoSettings { Language = "fr", Redo = true }, new[] { ("eng", 2, N), ("eng", 6, "") });
        Check("...with no French, nothing", redo == Had, redo);
        redo = Thought(new StereoSettings { Language = "fr", Redo = true, English = false }, done);
        Check("...with French first turned off, it gets one and English stays first", redo == "0* 1 2new 2", redo);
        // subtitles
        void S(string what, string language, string want, string sound, params (string, string, string)[] subs) { string is_ = Thought(new StereoSettings { Language = language }, new[] { (sound, 6, "") }, subs); Check($"{Languages.Name(language)} subtitles: {what}", is_ == "0new* 0 sub " + want, is_); }
        S("French sound: the forced ones in French", "fr", "2", "fre", ("fre", "Complet", "*"), ("eng", "", "!"), ("fra", "", "!"));
        S("French sound, only full ones: none", "fr", "-1", "fre", ("fre", "Full", "*"), ("eng", "", "!"));
        S("English sound: the full French ones", "fr", "2", "eng", ("eng", "Full", "*"), ("fre", "Forced", "!"), ("fra", "Full", ""));
        S("no French at all: left as they are", "fr", "as is", "eng", ("eng", "Full", "*"));
        S("the kind chosen", "pt-BR", "1", "eng", ("por", "Portugal", "*"), ("por", "Brazilian", ""));
        S("sound of another kind still counts as understood", "pt-BR", "-1", "pt-PT", ("por", "Full", "*"));
        Check("and with English chosen, just as before", Thought(new StereoSettings(), new[] { ("jpn", 6, "") }, new[] { ("fre", "", "*"), ("eng", "Full", "") }) == "0new* 0 sub 1");
    }

    /// <summary>A change of language, for new films only or for those already there too.</summary>
    static void Changing(string root)
    {
        string lib = Path.Combine(root, "changing"); string F(string n) => Path.Combine(lib, n + ".mkv");
        Directory.CreateDirectory(lib);
        DateTime then = DateTime.Now.AddDays(-10), change = DateTime.Now.AddDays(-5);
        void Make(string n, DateTime at) { File.WriteAllText(F(n), n); File.SetCreationTime(F(n), at); File.SetLastWriteTime(F(n), at); }
        foreach (var n in new[] { "done", "skipped", "waiting", "since" }) Make(n, then);
        Make("new", DateTime.Now.AddDays(-1));
        StereoRecord R(string n, string result, string rule) { var f = new FileInfo(F(n)); return new() { Title = n, Result = result, Rule = rule, Size = f.Length, Ticks = f.LastWriteTimeUtc.Ticks }; }
        Check("nothing looked at yet: a change needs no question", !Stereo.Begun);
        // (one done in English after the change has a new date)
        File.SetLastWriteTime(F("since"), DateTime.Now);
        Store.Save("stereo.json", new StereoBook { Files = { [F("done")] = R("done", "done", "2e"), [F("skipped")] = R("skipped", "skipped", "2e"), [F("since")] = R("since", "done", "2e") } });
        Stereo.Forget();
        Check("...and with some done, it does", Stereo.Begun);
        string By(string n, StereoSettings s, DateTime added = default) => Stereo.For(F(n), s, added).Language;
        bool Again(string n, StereoSettings s) => Stereo.Wanted(F(n), Stereo.For(F(n), s, default).Rule);
        var only = new StereoSettings();
        only.Change("fr", false, change);
        Check("new films only: those done, skipped and still to do go on with English", By("done", only) == "en" && By("skipped", only) == "en" && By("waiting", only) == "en" && By("since", only) == "en");
        Check("...none of those dealt with is looked at again, and the one to do still is", !Again("done", only) && !Again("skipped", only) && !Again("since", only) && Again("waiting", only));
        Check("...a new one goes by French, as does an old file that Plex has only now been given", By("new", only) == "fr" && By("waiting", only, DateTime.Now) == "fr");
        Check("...and it's said", Languages.AboutEarlier(only).Contains("stay with English"), Languages.AboutEarlier(only));
        only.Change("de", false, DateTime.Now.AddHours(-1));
        Check("changed again: each goes by what there was then", By("waiting", only) == "en" && By("new", only) == "fr" && By("new", only, DateTime.Now) == "de");
        Store.Save("settings.json", new Settings { Stereo = only });
        Check("...also after a restart", By("new", Settings.Load().Stereo) == "fr" && Settings.Load().Stereo.Earlier.Count == 2);
        File.Delete(Store.PathOf("settings.json"));
        only.Change("de", true, DateTime.Now);
        Check("those here too: all go by the new one, and are looked at again", only.Earlier.Count == 0 && only.Redo && new[] { "done", "skipped", "waiting", "since", "new" }.All(n => By(n, only) == "de" && Again(n, only)));
        Store.Save("stereo.json", new StereoBook());
        Stereo.Forget();
    }

    static void LanguageFilms(string root)
    {
        tools = Stereo.FindTools("");
        Check("ffmpeg is found", tools != null);
        if (tools == null) return;
        string dir = Path.Combine(root, "films"); string F(string n) => Path.Combine(dir, n);
        Directory.CreateDirectory(dir);
        const string five = "sine=440:duration=3:sample_rate=48000,aformat=channel_layouts=mono,pan=5.1|FL=c0|FR=c0|FC=c0|LFE=c0|BL=c0|BR=c0";
        void Film(string to, params (string lang, string title)[] tracks)
        {
            var a = new List<string> { "-f", "lavfi", "-i", "testsrc2=size=64x36:rate=12:duration=3", "-f", "lavfi", "-i", five, "-map", "0:v" };
            foreach (var _ in tracks) a.AddRange(new[] { "-map", "1:a" });
            a.AddRange(new[] { "-c:v", "libx264", "-c:a", "ac3" });
            for (int i = 0; i < tracks.Length; i++) a.AddRange(new[] { $"-metadata:s:a:{i}", "language=" + tracks[i].lang, $"-metadata:s:a:{i}", (to.EndsWith(".mp4") ? "handler_name=" : "title=") + tracks[i].title, $"-disposition:a:{i}", i == 0 ? "default" : "0" });
            if (to.EndsWith(".mkv")) a.AddRange(new[] { "-write_crc32", "0" });
            FF(a.Append(to).ToArray());
        }
        string Say(string f) => string.Join(" | ", Stereo.Probe(tools, f, CancellationToken.None).Of("audio").Select(t => $"{t.Language}{t.Channels}{(t.Default ? "*" : "")} {t.Title}".Trim()));
        string Do(string f, StereoSettings s, int keep = 0) { try { return Stereo.Do(f, Path.GetFileName(f), s, tools, keep, (_, _) => { }, CancellationToken.None) ? "done" : "skipped"; } catch (BackupException e) { return e.Message; } }
        const string N = Stereo.TrackTitle;

        var fr = new StereoSettings { Language = "fr" };
        foreach (var ext in new[] { "mkv", "mp4" })
        {
            string f = F("French." + ext);
            Film(f, ("eng", "a"), ("fre", "b"));
            string how = Do(f, fr), is_ = Say(f);
            Check($"{ext}: French gets a stereo track, and is first", how == "done" && is_.Split(" | ") is var t && t.Length == 4 && t[0].EndsWith("2* " + N) && t[0][..3] is "fre" or "fra" && t[1].StartsWith("eng2 "), how + ": " + is_);
            Check($"{ext}: ...and once is enough", Do(f, fr) == "skipped" && Say(f) == is_ && !Stereo.Wanted(f, fr.Rule));
        }

        // the fuller language, as other programs write it beside "spa" (here in place of a title of just the right length)
        string s2 = F("Kinds.mkv");
        Film(s2, ("eng", ""), ("spa", "PLACE-ONE!"), ("spa", "PLACE-TWO!"));
        var bytes = File.ReadAllBytes(s2);
        void Put(string title, string tag)
        {
            var was = new byte[] { 0x53, 0x6E, 0x8A }.Concat(Encoding.ASCII.GetBytes(title)).ToArray();
            var now = new byte[] { 0x22, 0xB5, 0x9D, (byte)(0x80 | tag.Length) }.Concat(Encoding.ASCII.GetBytes(tag)).ToArray();
            now = now.Concat(new byte[] { 0xEC, (byte)(0x80 | was.Length - now.Length - 2) }).Concat(new byte[was.Length - now.Length - 2]).ToArray();
            int at = bytes.AsSpan().IndexOf(was);
            now.CopyTo(bytes, at);
        }
        Put("PLACE-ONE!", "es-419"); Put("PLACE-TWO!", "es-ES");
        File.WriteAllBytes(s2, bytes);
        var a2 = Stereo.Probe(tools, s2, CancellationToken.None).Of("audio");
        Check("an MKV's fuller languages are read", a2.Select(t => t.Fuller).SequenceEqual(new[] { "", "es-419", "es-ES" }) && a2[1].Language == "spa", string.Join(",", a2.Select(t => t.Language + "/" + t.Fuller)));
        string s3 = F("Kinds for English.mkv");
        File.Copy(s2, s3);
        var spain = new StereoSettings { Language = "es-ES" };
        string got = Do(s2, spain) + ": " + Say(s2);
        Check("Spain's is first, and titles say what the new file's tags can't", got == $"done: spa2* {N} - Spanish (Spain) | eng2 {N} | eng6 | spa6 Spanish (Latin America) | spa6 Spanish (Spain)", got);
        Check("...once is enough", Do(s2, spain) == "skipped");
        got = Do(s3, new StereoSettings()) + ": " + Say(s3);
        Check("...and for English, titles are as they always were", got == $"done: eng2* {N} | eng6 | spa6 | spa6", got);

        // the choice changed after: the very original's still the one kept
        string turn = F("Turn.mkv");
        Film(turn, ("eng", "a"), ("ger", "b"));
        long size = new FileInfo(turn).Length;
        Do(turn, new StereoSettings(), 7);
        string kept = Stereo.Records().First(r => r.file == turn).r.Kept;
        var de = new StereoSettings();
        de.Change("de", true, DateTime.Now);
        Check("changed to German for those here too: wanted again", Stereo.Wanted(turn, de.Rule));
        got = Do(turn, de, 7) + ": " + Say(turn);
        Check("...German gets one, before the English one", got == $"done: ger2* {N} | eng2 {N} | eng6 a | ger6 b", got);
        Check("...once is enough, and the very original's still kept", Do(turn, de, 7) == "skipped" && Stereo.Records().First(r => r.file == turn).r.Kept == kept && new FileInfo(kept).Length == size);
        Stereo.PutBack(turn);
        Check("...and can be put back", new FileInfo(turn).Length == size && Say(turn) == "eng6* a | ger6 b");
        string two = F("Order.mkv");
        Film(two, ("spa", "Latino"), ("spa", "Castellano"));
        FF("-i", two, "-map", "0", "-c:v", "copy", "-c:a", "ac3", "-ac", "2", F("Order2.mkv"));
        Do(F("Order2.mkv"), spain);
        Check("only put in order: the list says in which language", Stereo.Records().First(r => r.file == F("Order2.mkv")).r is { Result: "done", Why: "Spanish (Spain) put first" } && Say(F("Order2.mkv")).StartsWith("spa2* Castellano"), Say(F("Order2.mkv")));
        Check("nothing's left about", Directory.GetFiles(dir).All(f => !f.Contains(".stereo-")) && Directory.GetFiles(Env.Data, "stereo-*-*").Length == 0);
    }
}

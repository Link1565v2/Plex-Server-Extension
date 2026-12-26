using System.Text.RegularExpressions;

namespace PlexBackupApp;

/// <summary>The languages Stereo Sound can put first, and which of them a track is in.</summary>
public static class Languages
{
    /// <param name="Tags">What in a fuller tag means this kind: a region (the br of pt-BR), or a code of its own. "*": any other region.</param>
    /// <param name="Words">What in a track's title means it.</param>
    record Kind(string Code, string Name, string[] Tags, string Words);
    /// <param name="Codes">Every code for it: two letters, and three, which for some there are two of (fre and fra).</param>
    /// <param name="Apart">Its kinds are as good as languages of their own, so one's never used for another.</param>
    record Language(string Code, string Name, string Codes, bool Apart = false, params Kind[] Kinds)
    {
        public readonly string[] All = Codes.Split(' ');
    }

    public const string English = "en";

    static readonly Language[] Known =
    {
        new("sq", "Albanian", "sq alb sqi"), new("ar", "Arabic", "ar ara"), new("hy", "Armenian", "hy arm hye"), new("eu", "Basque", "eu baq eus"), new("bn", "Bengali", "bn ben"),
        new("bs", "Bosnian", "bs bos"), new("bg", "Bulgarian", "bg bul"), new("ca", "Catalan", "ca cat"),
        new("zh", "Chinese", "zh chi zho cmn yue", true,
            new Kind("zh-yue", "Chinese (Cantonese)", new[] { "yue", "hk", "mo" }, @"cantonese|廣東話|广东话|粤语|粵語"),
            new Kind("zh-cmn", "Chinese (Mandarin)", new[] { "cmn", "cn", "tw", "sg" }, @"mandarin|putonghua|guoyu|普通话|普通話|国语|國語")),
        new("hr", "Croatian", "hr hrv scr"), new("cs", "Czech", "cs cze ces"), new("da", "Danish", "da dan"),
        new("nl", "Dutch", "nl dut nld vls", false,
            new Kind("nl-BE", "Dutch (Belgium, Flemish)", new[] { "vls", "be" }, @"flemish|vlaams|\bbelgi"),
            new Kind("nl-NL", "Dutch (Netherlands)", new[] { "nl" }, @"\bnetherlands\b|\bnederland\b|\bholland")),
        new(English, "English", "en eng"), new("et", "Estonian", "et est"), new("fil", "Filipino", "fil tl tgl"), new("fi", "Finnish", "fi fin"),
        new("fr", "French", "fr fre fra", false,
            new Kind("fr-CA", "French (Canada)", new[] { "ca" }, @"canad|qu[eé]b|\bvfq\b"),
            new Kind("fr-FR", "French (France)", new[] { "fr" }, @"\bvff\b|\btruefrench\b|\bfrance\b|parisian|european")),
        new("gl", "Galician", "gl glg"), new("ka", "Georgian", "ka geo kat"), new("de", "German", "de ger deu"), new("el", "Greek", "el gre ell"), new("gu", "Gujarati", "gu guj"),
        new("he", "Hebrew", "he iw heb"), new("hi", "Hindi", "hi hin"), new("hu", "Hungarian", "hu hun"), new("is", "Icelandic", "is ice isl"), new("id", "Indonesian", "id in ind"),
        new("ga", "Irish", "ga gle"), new("it", "Italian", "it ita"), new("ja", "Japanese", "ja jpn"), new("kn", "Kannada", "kn kan"), new("ko", "Korean", "ko kor"),
        new("lv", "Latvian", "lv lav"), new("lt", "Lithuanian", "lt lit"), new("mk", "Macedonian", "mk mac mkd"), new("ms", "Malay", "ms may msa zsm"), new("ml", "Malayalam", "ml mal"),
        new("mr", "Marathi", "mr mar"), new("no", "Norwegian", "no nor nb nob nn nno"), new("fa", "Persian", "fa per fas"), new("pl", "Polish", "pl pol"),
        new("pt", "Portuguese", "pt por", false,
            new Kind("pt-BR", "Portuguese (Brazil)", new[] { "br" }, @"bra[sz]il|\bpt-?br\b"),
            new Kind("pt-PT", "Portuguese (Portugal)", new[] { "pt", "*" }, @"\bportugal\b|european|europeu|\bpt-?pt\b")),
        new("pa", "Punjabi", "pa pan"), new("ro", "Romanian", "ro mo rum ron mol"), new("ru", "Russian", "ru rus"), new("sr", "Serbian", "sr scc srp"),
        new("sk", "Slovak", "sk slo slk"), new("sl", "Slovenian", "sl slv"),
        new("es", "Spanish", "es spa", false,
            new Kind("es-419", "Spanish (Latin America)", new[] { "419", "*" }, @"\blatin|\blatam\b|hispanoam|\bm[eé]xic"),
            new Kind("es-ES", "Spanish (Spain)", new[] { "es" }, @"castil|castell|\bspain\b|\bespa[nñ]a\b|european|europeo")),
        new("sv", "Swedish", "sv swe"), new("ta", "Tamil", "ta tam"), new("te", "Telugu", "te tel"), new("th", "Thai", "th tha"), new("tr", "Turkish", "tr tur"),
        new("uk", "Ukrainian", "uk ukr"), new("ur", "Urdu", "ur urd"), new("vi", "Vietnamese", "vi vie"), new("cy", "Welsh", "cy wel cym")
    };

    /// <summary>What can be chosen: a language of any kind, then its kinds.</summary>
    public static readonly (string code, string name)[] Choices = Known.SelectMany(l => l.Kinds.Select(k => (k.Code, k.Name)).Prepend((l.Code, l.Kinds.Length > 0 ? l.Name + " (any)" : l.Name))).ToArray();

    static (Language l, Kind k) Of(string choice)
    {
        foreach (var l in Known)
        {
            if (l.Code == choice) return (l, null);
            if (l.Kinds.FirstOrDefault(k => k.Code == choice) is Kind k) return (l, k);
        }
        return (null, null);
    }

    /// <summary>One that can be chosen: what's not known (a newer version's, say) is English.</summary>
    public static string Right(string choice) => Of(choice).l == null ? English : choice;
    public static string Name(string choice) => Of(Right(choice)) is var (l, k) ? k?.Name ?? l.Name : "";
    /// <summary>Whether it comes in kinds that a file may not tell apart.</summary>
    public static bool HasKinds(string choice) => Of(Right(choice)).l.Kinds.Length > 0;
    /// <summary>Its name without the kind.</summary>
    public static string Plain(string choice) => Of(Right(choice)).l.Name;

    static string[] Parts(string tag) => (tag ?? "").Trim().ToLowerInvariant().Split('.', '@')[0].Split('-', '_');
    static Language In(string[] parts) => Known.FirstOrDefault(l => l.All.Contains(parts[0]));

    /// <summary>Which kind of its language a track says it is, by its tag or else its title, or null.</summary>
    static Kind KindOf(Language l, string[] tag, string title)
    {
        if (l.Kinds.Length == 0) return null;
        var said = tag.Skip(1).Where(p => p.Length == 2 || p.Length == 3).Append(tag[0].Length == 3 ? tag[0] : "").Where(p => p != "").ToList();
        if (l.Kinds.FirstOrDefault(k => said.Any(k.Tags.Contains)) is Kind sure) return sure;
        if (tag.Skip(1).Any(p => p.Length == 2 || p.Length == 3 && p.All(char.IsAsciiDigit)) && l.Kinds.FirstOrDefault(k => k.Tags.Contains("*")) is Kind other) return other;
        var named = l.Kinds.Where(k => Regex.IsMatch(title ?? "", k.Words, RegexOptions.IgnoreCase)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>How well a track suits a choice: 0 it's that, 1 it's the language but doesn't say which kind, 2 it's another
    /// kind of it, -1 it's another language (or doesn't say).</summary>
    public static int Fit(string choice, string tag, string title)
    {
        var (want, kind) = Of(Right(choice));
        var parts = Parts(tag);
        if (In(parts) != want) return -1;
        if (kind == null) return 0;
        var is_ = KindOf(want, parts, title);
        return is_ == kind ? 0 : is_ == null ? 1 : want.Apart ? -1 : 2;
    }

    /// <summary>The name of the kind it says it is, or null.</summary>
    public static string KindName(string tag, string title) { var p = Parts(tag); return In(p) is Language l ? KindOf(l, p, title)?.Name : null; }
    public static bool SameLanguage(string a, string b) => In(Parts(a)) is Language l && l == In(Parts(b));

    /// <summary>The choice that goes with a computer's own language ("fr-CA", or "fr_CA.UTF-8" as Linux says it), or null when it isn't in the list.</summary>
    public static string FromSystem(string name)
    {
        var parts = Parts(name);
        return In(parts) is Language l ? KindOf(l, parts, "")?.Code ?? l.Code : null;
    }

    /// <summary>What a new StormKeeper starts with. (One with settings from before there was a choice stays with English.)</summary>
    public static string Default => FromSystem(Os.Language) ?? English;

    public static string AboutKinds(string choice) => !HasKinds(choice) ? "" : $"Many files only say {Plain(choice)}, and not which kind. It's told by a fuller language code or the track's title, where there is one. "
        + (Of(Right(choice)) is (_, null) ? "This takes any kind: whichever is first in the file." : Of(Right(choice)).l.Apart ? "One that doesn't say is taken for the kind you've chosen; one that says it's another kind isn't used."
        : $"One that says it's the kind you've chosen is used first, then one that doesn't say, then any other {Plain(choice)}.");
    public static string WhatRedoing(string choice) => $"each is looked at again, and those with {Plain(choice)} sound may be copied again to have it first and in clear stereo. That can take many nights for a big library. Stereo tracks they already have stay.";
    public static string AboutEarlier(StereoSettings s) => string.Join(" ", s.Earlier.Where(e => e.Language != s.Language || s.Earlier.Count > 1).Select(e => $"Films that were here before {e.Until:d MMM yyyy} stay with {Name(e.Language)}."));

    /// <summary>What was found out about the computer's own language, for beside the choice.</summary>
    public static string AboutSystem()
    {
        string is_ = Os.Language, name = FromSystem(is_) is string c ? Name(c) : null;
        return name != null ? $"{Os.LanguageOf} is set to {name}."
            : string.IsNullOrEmpty(is_) ? $"{Os.LanguageOf} doesn't say what language it's in, so English is what this starts with. Choose yours."
            : $"{Os.LanguageOf} is set to {Os.LanguageName(is_)}, which isn't in this list, so English is what this starts with. Choose the one you'd like.";
    }
}

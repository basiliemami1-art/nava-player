using System.Text;

namespace NavaPlayer.Subtitles;

internal static class SubtitleLanguage
{
    // Tell the translator how to write dialogue, without rewriting imported subtitles.
    internal static string WritingGuide(TargetLang target) => target.Code switch
    {
        "en" => "Use idiomatic contractions where natural, sentence case and correct apostrophes. Keep dialogue concise.",
        "fa" => "Use Persian ک and ی, نیم‌فاصله in می‌روم and کتاب‌ها, punctuation ، ؛ ؟ and consistent تو or شما. Preserve ezafe where needed.",
        "ar" => "Use fluent Modern Standard Arabic, Arabic ي and ك, hamza, ة and ى correctly, and ، ؛ ؟. Avoid unnecessary vowel marks.",
        "es" => "Keep accents, ñ, opening and closing ¿…? and ¡…!, and consistent tú or usted. Avoid English word order.",
        "fr" => "Keep accents, ligatures and elisions. Use French nonbreaking spacing before double punctuation and inside « … ». Keep tu or vous consistent.",
        "de" => "Capitalize nouns and formal Sie. Keep umlauts, ß, compound spellings, clause commas and German quotation marks.",
        "it" => "Respect Italian elision, apostrophes and accents (è versus e, perché). Keep tu or Lei consistent.",
        "pt" => "Use idiomatic Brazilian Portuguese, correct accents, nasal vowels, crase and pronoun placement. Keep forms of address consistent.",
        "ru" => "Use Russian Cyrillic, ё where needed, proper case and aspect, «ёлочки» and dialogue dashes. Keep ты or вы consistent.",
        "uk" => "Use Ukrainian і, ї, є, ґ, apostrophes and vocatives correctly. Avoid Russian calques. Use Ukrainian quotation marks and dashes.",
        "pl" => "Keep Polish diacritics, inflection, vocatives and clause commas. Use „…” and appropriate Pan or Pani forms.",
        "nl" => "Use Dutch compound spellings, correct apostrophes and separable verbs. Keep je or u consistent.",
        "tr" => "Respect Turkish İ/i and I/ı, vowel harmony, proper-name suffix apostrophes and separate question particles mı/mi/mu/mü.",
        "hi" => "Use natural Hindi in Devanagari. Keep matras, conjuncts, nasal signs and nukta intact. Use । where appropriate and consistent आप or तुम.",
        "ur" => "Use idiomatic Urdu, including ی، ے، ک، ہ، ھ and ں where appropriate. Use Urdu ، ؟ ۔ and natural آپ or تم.",
        "id" => "Follow Indonesian spelling. Distinguish di and ke as prepositions from prefixes. Keep reduplication and forms of address natural.",
        "vi" => "Preserve Vietnamese vowel letters and tone marks. Space syllables correctly and choose address terms for age, relationship and context.",
        "zh-CN" => "Use Simplified Chinese, Chinese punctuation ，。？！、 and natural concise phrasing. Do not insert spaces between Han characters.",
        "ja" => "Use natural Japanese kanji and kana, particles and consistent politeness. Avoid spaces between Japanese characters and omit redundant pronouns.",
        "ko" => "Use natural Korean Hangul, correct word spacing and attached particles. Match honorifics and speech levels to the relationship.",
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // Detect clear script mismatches only. Provider tags distinguish languages sharing a script.
    private static bool InScript(string code, int c) => code switch
    {
        "ar" or "fa" or "ur" => c is >= 0x0600 and <= 0x06FF or >= 0x0750 and <= 0x077F
            or >= 0x0870 and <= 0x08FF or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF,
        "ru" or "uk" => c is >= 0x0400 and <= 0x052F,
        "hi" => c is >= 0x0900 and <= 0x097F or >= 0xA8E0 and <= 0xA8FF,
        "zh-CN" => Han(c),
        "ja" => Han(c) || c is >= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F,
        "ko" => Han(c) || c is >= 0xAC00 and <= 0xD7FF or >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F,
        _ => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0x00C0 and <= 0x024F
            or >= 0x1E00 and <= 0x1EFF or >= 0xFF21 and <= 0xFF5A,
    };

    private static bool Han(int c) => c is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF
        or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF;

    internal static (double Fit, string Why) ContentFit(IReadOnlyList<SubtitleCue> cues, TargetLang target, double duration)
    {
        if (cues.Count < 20) return (-1000, "too few lines");
        int letters = 0, matching = 0, garbled = 0;
        // Count dialogue only. ASS headers, CSS, timestamps and HTML may be entirely Latin.
        foreach (var cue in cues)
            foreach (var rune in cue.Text.EnumerateRunes())
            {
                if (rune.Value == 0xFFFD) garbled++;
                if (!Rune.IsLetter(rune)) continue;
                letters++;
                if (InScript(target.Code, rune.Value)) matching++;
            }
        if (garbled > Math.Max(3, letters / 100)) return (-1000, $"garbled ({garbled})");
        double share = letters == 0 ? 0 : (double)matching / letters;
        if (share < 0.25) return (-1000, $"unexpected script for {target.Code} ({share:P0})");
        double fit = 0;
        var why = new List<string> { $"{target.Code} script {share:P0}" };
        if (duration > 600)
        {
            double last = cues.Max(c => c.End), first = cues.Min(c => c.Start);
            double cover = last / duration;
            why.Add($"covers {cover:P0}");
            // 23.976 vs 25 fps differ by 4%: alignment fixes that; much more is another cut (or a part of the film)
            if (cover < 0.7 || cover > 1.12) fit -= 150;
            else if (cover < 0.85 || cover > 1.06) fit -= 40;
            else fit += 30;
            if (first > duration * 0.2) fit -= 60;
            double perMinute = cues.Count / (duration / 60);
            if (perMinute < 2) { fit -= 25; why.Add("sparse"); }
        }
        return (fit, string.Join(", ", why));
    }
}

using System.Text.RegularExpressions;
using Muxarr.Core.Language;

namespace Muxarr.Core.MkvToolNix;

/// <summary>
/// Spots a track name that only repeats what the standardized name already says. Release groups
/// often name a commentary subtitle "English (Commentary)" or an SDH one "English SDH", and
/// putting that text into "{language} (Commentary) - {description} - {codec}" would say it twice.
/// </summary>
public static class RedundantName
{
    // Words that say the same thing: once the name holds one of a group, the others add nothing.
    // Kept in one place so a v2 setting can let the user add their own (with Filler below).
    private static readonly string[][] SameMeaning =
    [
        ["Commentary", "Commentaries", "Comment", "Comments", "Commentaire", "Kommentar", "Comentario", "Commento"],
        ["SDH", "CC", "HI", "HOH", "SHD"],
        ["Forced", "Foreign", "Signs"],
        ["AD", "Descriptive"],
        ["Dub", "Dubbed", "Dubbing"],
    ];

    // Words that never tell one track from another ("English Commentary Subtitles").
    private static readonly string[] Filler = ["Sub", "Subs", "Subtitle", "Subtitles", "Track"];

    // Letters and digits; brackets, dashes and other separators are not words.
    private static readonly Regex WordRegex = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>What a name's text adds to the rest of a name, from <see cref="Check"/>.</summary>
    /// <param name="Redundant">Every word is already said: leave the text out.</param>
    /// <param name="Number">
    /// The text only adds a number to a word the name already says ("English (Commentary #1)"
    /// next to "English (Commentary) - PGS"): leave the text out and write "#1" after
    /// <paramref name="After"/>, the name's own word for it.
    /// </param>
    public readonly record struct Leftover(bool Redundant, string? Number = null, string? After = null);

    /// <summary>
    /// True when <paramref name="text"/> has words and every one of them is already in
    /// <paramref name="name"/>, counting the language's other names and codes ("ENG", "Français")
    /// and the words in <see cref="SameMeaning"/> as said once the name says one of them, and
    /// <see cref="Filler"/> words as always said.
    /// "English (Commentary)" adds nothing to "English (Commentary) - PGS";
    /// "Commentary with the director" does.
    /// </summary>
    public static bool AddsNothing(string? text, string name, string? language) =>
        Check(text, name, language).Redundant;

    /// <summary>
    /// <see cref="AddsNothing"/>, and also spots text that only numbers a word the name already
    /// says: "English (Commentary #2)" next to "English (Commentary) - PGS" gives #2 after
    /// "Commentary", so two commentaries stay apart without saying Commentary twice.
    /// </summary>
    public static Leftover Check(string? text, string name, string? language)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new Leftover(false);
        }

        var words = Words(text);
        if (words.Count == 0)
        {
            return new Leftover(false);
        }

        var nameWords = Words(name);
        if (nameWords.Count == 0)
        {
            return new Leftover(false);
        }

        var said = Said(nameWords, language);
        // A number on a flag word always says something: "Commentary #2" tells two commentaries
        // apart even when the name happens to hold a 2 ("AC-3 2.0").
        var unsaid = words.Where((w, i) => !said.Contains(w) || (IsNumber(w) && i > 0 && IsFlagWord(words[i - 1])))
            .ToList();
        if (unsaid.Count == 0)
        {
            return new Leftover(true);
        }

        // One number, right after a flag word the name says in its own way: "Commentary #1", "SDH 2".
        if (unsaid.Count == 1 && IsNumber(unsaid[0]))
        {
            var at = words.IndexOf(unsaid[0]);
            var before = at > 0 ? words[at - 1] : null;
            var same = before == null ? null
                : SameMeaning.FirstOrDefault(g => g.Contains(before, StringComparer.OrdinalIgnoreCase));
            var after = same == null ? null
                : nameWords.FirstOrDefault(w => same.Contains(w, StringComparer.OrdinalIgnoreCase));
            if (after != null)
            {
                return new Leftover(false, unsaid[0].TrimStart('0') is { Length: > 0 } n ? n : "0", after);
            }
        }

        return new Leftover(false);
    }

    /// <summary>
    /// Writes "#<paramref name="number"/>" after the first <paramref name="after"/> in
    /// <paramref name="name"/>, unless a number already follows it.
    /// </summary>
    public static string WriteNumber(string name, string after, string number)
    {
        var word = new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(after)}(?![\p{{L}}\p{{N}}])(?!\s*#?\d)",
            RegexOptions.IgnoreCase);
        return word.Replace(name, m => $"{m.Value} #{number}", 1);
    }

    /// <summary>
    /// The note in brackets after the language in a name no template wrote: "Trivia" from
    /// "English (Trivia)" or "English [Trivia]". Null when the name is not the language and a
    /// note, so a release tag ("Surround 5.1") is not mistaken for one.
    /// </summary>
    public static string? LanguageNote(string? name, string? language)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var match = NoteRegex.Match(name.Trim());
        if (!match.Success)
        {
            return null;
        }

        var lead = Words(match.Groups["lead"].Value);
        var aliases = Aliases(language);
        if (lead.Count == 0 || !lead.All(w => aliases.Contains(w)))
        {
            return null;
        }

        var note = match.Groups["note"].Value.Trim();
        return note.Length == 0 ? null : note;
    }

    // "English (Trivia)", "English [Trivia]": the language, then one bracketed note at the end.
    private static readonly Regex NoteRegex = new(@"^(?<lead>[^()\[\]]+?)\s*[(\[](?<note>[^()\[\]]+)[)\]]$",
        RegexOptions.Compiled);

    private static HashSet<string> Said(IEnumerable<string> nameWords, string? language)
    {
        var said = new HashSet<string>(nameWords, StringComparer.OrdinalIgnoreCase);

        // Every way of naming the language counts once the name names it one way.
        var aliases = Aliases(language);
        if (aliases.Any(said.Contains))
        {
            said.UnionWith(aliases);
        }

        foreach (var group in SameMeaning)
        {
            if (group.Any(said.Contains))
            {
                said.UnionWith(group);
            }
        }

        said.UnionWith(Filler);
        return said;
    }

    private static HashSet<string> Aliases(string? language)
    {
        var iso = IsoLanguage.Find(language);
        // A regional variant's own words count too: "French (Canadian)" says French (Canada).
        return new[] { language, iso.Name, iso.NativeName, iso.TwoLetterCode }
            .Concat(iso.ThreeLetterCodes)
            .Concat(LanguageVariants.Markers(iso))
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .SelectMany(a => Words(a!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsFlagWord(string word) =>
        SameMeaning.Any(g => g.Contains(word, StringComparer.OrdinalIgnoreCase));

    private static bool IsNumber(string word) => word.Length <= 3 && word.All(char.IsAsciiDigit);

    private static List<string> Words(string text) =>
        WordRegex.Matches(text).Select(m => m.Value).ToList();
}

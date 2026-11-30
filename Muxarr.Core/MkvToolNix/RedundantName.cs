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

    /// <summary>
    /// True when <paramref name="text"/> has words and every one of them is already in
    /// <paramref name="name"/>, counting the language's other names and codes ("ENG", "Français")
    /// and the words in <see cref="SameMeaning"/> as said once the name says one of them, and
    /// <see cref="Filler"/> words as always said.
    /// "English (Commentary)" adds nothing to "English (Commentary) - PGS";
    /// "Commentary with the director" does.
    /// </summary>
    public static bool AddsNothing(string? text, string name, string? language)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var words = Words(text);
        if (words.Count == 0)
        {
            return false;
        }

        var said = new HashSet<string>(Words(name), StringComparer.OrdinalIgnoreCase);
        if (said.Count == 0)
        {
            return false;
        }

        // Every way of naming the language counts once the name names it one way.
        var iso = IsoLanguage.Find(language);
        var aliases = new[] { language, iso.Name, iso.NativeName, iso.TwoLetterCode }
            .Concat(iso.ThreeLetterCodes)
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .SelectMany(a => Words(a!))
            .ToList();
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
        return words.All(said.Contains);
    }

    private static List<string> Words(string text) =>
        WordRegex.Matches(text).Select(m => m.Value).ToList();
}

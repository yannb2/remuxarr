using System.Text.RegularExpressions;
using Arrkit.Library;

namespace Muxarr.Core.Utilities;

/// <summary>
///     Scene-style release names written into Sonarr/Radarr's file record, the way homelab
///     fix_file_info.py writes them. The rename-only custom formats ([GBR], [AVC]...) read words in the
///     stored release name or the current file name, never the MKV's own tags, so a country set in
///     the DISC_COUNTRY tag only reaches the file name through the release name.
/// </summary>
public static partial class ReleaseTitles
{
    /// <summary>
    ///     Ends every name written here (and by fix_file_info.py). tag_release.py then keeps the MKV's
    ///     RELEASE_NAME, and the codec formats trust the codec word in such a name over the file name.
    /// </summary>
    public const string Marker = "NAMEFIX";

    /// <summary>
    ///     The release name with this country in it, ready for the arr's file editor: words joined by
    ///     dots, other country words after the resolution taken out, the file's codec word added when
    ///     the release name has none (a -NAMEFIX name without one loses its [AVC]/[HEVC]), and the
    ///     group kept before the -NAMEFIX marker.
    ///     "Heat (1995) [2160p][BD Remux]-YBRIP" with [HEVC] in the file name and GBR gives
    ///     "Heat.1995.2160p.HEVC.BD.Remux.YBRIP.GBR-NAMEFIX".
    /// </summary>
    public static string WithCountry(string releaseTitle, string currentFileName, string country)
    {
        var title = Dotted(WithoutExtension(releaseTitle));
        if (title.EndsWith("-" + Marker, StringComparison.OrdinalIgnoreCase))
        {
            title = title[..^(Marker.Length + 1)];
        }

        (title, var group) = SplitGroup(title);

        // A country changed in the tag: the old one goes, when it sits among the release details.
        var resolution = ResolutionRegex().Match(title);
        if (resolution.Success)
        {
            var details = Countries.WordRegex().Replace(title[resolution.Index..],
                m => Countries.Normalize(m.Value) == country ? m.Value : "");
            title = Dotted(title[..resolution.Index] + details);
            resolution = ResolutionRegex().Match(title);
        }

        if (!CodecRegex().IsMatch(title))
        {
            var codec = CodecRegex().Match(Dotted(WithoutExtension(currentFileName)));
            if (codec.Success)
            {
                var word = Dotted(codec.Value);
                title = resolution.Success
                    ? $"{title[..(resolution.Index + resolution.Length)]}.{word}{title[(resolution.Index + resolution.Length)..]}"
                    : $"{title}.{word}";
            }
        }

        if (!Countries.InName(title).Contains(country))
        {
            title = $"{title}.{country}";
        }

        return (group.Length > 0 ? $"{title}-{group}" : title) + "-" + Marker;
    }

    /// <summary>What a release or file name looks like as a scene name: words joined by dots, no spaces or brackets.</summary>
    public static string Dotted(string text)
    {
        text = NotWordRegex().Replace(text, ".");
        text = LooseDashRegex().Replace(text, ".");
        return DotsRegex().Replace(text, ".").Trim('.', '-');
    }

    private static string WithoutExtension(string name)
    {
        var file = name.Replace('\\', '/');
        file = file[(file.LastIndexOf('/') + 1)..];
        return VideoExtensionRegex().Replace(file, "");
    }

    private static (string Title, string Group) SplitGroup(string title)
    {
        var match = GroupRegex().Match(title);
        if (!match.Success || NotAGroupRegex().IsMatch(title[..(match.Index + match.Length)]))
        {
            return (title, "");
        }

        return (title[..match.Index], match.Groups[1].Value);
    }

    [GeneratedRegex(@"[^A-Za-z0-9+\-]+")]
    private static partial Regex NotWordRegex();

    // " - " separators and a "-" next to a bracket
    [GeneratedRegex(@"\.?-\.|\.-\.?")]
    private static partial Regex LooseDashRegex();

    [GeneratedRegex(@"\.{2,}")]
    private static partial Regex DotsRegex();

    [GeneratedRegex(@"\.(mkv|mp4|m4v|avi|ts|m2ts|wmv)$", RegexOptions.IgnoreCase)]
    private static partial Regex VideoExtensionRegex();

    [GeneratedRegex(@"-([A-Za-z0-9]+)$")]
    private static partial Regex GroupRegex();

    [GeneratedRegex(@"(WEB-DL|DTS-HD|DTS-X|DTS-MA|DTS-ES|Blu-Ray|HE-AAC)$", RegexOptions.IgnoreCase)]
    private static partial Regex NotAGroupRegex();

    [GeneratedRegex(@"\b(2160p|1080p|1080i|720p|576p|480p)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ResolutionRegex();

    // The codec words the codec custom formats read (homelab create_rename_cfs.py)
    [GeneratedRegex(@"\b(AVC|[xh][ .]?264|HEVC|[xh][ .]?265|VC[ .-]?1|MPEG[ .-]?2)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CodecRegex();
}

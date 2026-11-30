using System.Text.RegularExpressions;
using Muxarr.Core.Extensions;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;

namespace Muxarr.Data.Extensions;

/// <summary>
/// The global tags that describe the file's own video (DV_PROFILE, HDR_FORMAT, VIDEO_CODEC) and the
/// file title, kept in step with the file whenever Remuxarr writes it: read from the video track that
/// goes out, spelled as tag_release.py and Ripparr write them, so a remux never leaves them stale.
/// Hand edits win: a tag or title the custom conversion changes is left as typed. IDs, SOURCE,
/// EDITION and the other tags stay as they are; the title follows EDITION, not the other way round.
/// </summary>
public static partial class FollowedTags
{
    public const string DvProfileTag = "DV_PROFILE";
    public const string HdrFormatTag = "HDR_FORMAT";
    public const string VideoCodecTag = "VIDEO_CODEC";
    public const string EditionTag = "EDITION";

    /// <summary>The tags kept in step with the video, in the order they are listed.</summary>
    public static readonly IReadOnlyList<string> Names = [VideoCodecTag, HdrFormatTag, DvProfileTag];

    /// <summary>
    /// The tags tag_release.py and Ripparr write. A file with none of them was not tagged by either, so
    /// nothing is added to it and its title is not checked; changes and removals still apply.
    /// </summary>
    public static readonly IReadOnlySet<string> TaggedMarkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "TMDB", "IMDB", "TVDB2", "RELEASE_NAME", "RELEASE_GROUP", "SOURCE", VideoCodecTag, HdrFormatTag,
        DvProfileTag, EditionTag, "ORIGINAL_LANGUAGE", "QUALITY", "IMPORTED", "RIPPED_WITH"
    };

    /// <summary>True when tag_release.py or Ripparr tagged the file (it has one of their tags).</summary>
    public static bool IsTagged(IReadOnlyList<FileTag> tags)
    {
        return tags.Any(t => TaggedMarkers.Contains(t.Name.Trim()) && !string.IsNullOrWhiteSpace(t.Value));
    }

    /// <summary>One tag to change: Value null removes it, Current null adds it.</summary>
    public sealed record TagUpdate(string Name, string? Current, string? Value, string Reason)
    {
        public bool Removes => Value == null;

        public override string ToString() => Removes
            ? $"{Name}: remove \"{Current}\" ({Reason})"
            : Current == null
                ? $"{Name}: add \"{Value}\" ({Reason})"
                : $"{Name}: \"{Current}\" -> \"{Value}\" ({Reason})";
    }

    /// <summary>The file title, when it has to change.</summary>
    public sealed record TitleUpdate(string Current, string Value, string Reason)
    {
        public override string ToString() => $"Title: \"{Current}\" -> \"{Value}\" ({Reason})";
    }

    /// <summary>
    /// What a conversion writes on top of what it was asked for. Tags is the whole tag list to write
    /// when there are tag updates (null otherwise); Warnings are title problems left to the user.
    /// </summary>
    public sealed record Result(
        IReadOnlyList<TagUpdate> Updates,
        List<FileTag>? Tags,
        TitleUpdate? Title,
        IReadOnlyList<string> Warnings)
    {
        public static readonly Result None = new([], null, null, []);

        public bool HasUpdates => Updates.Count > 0 || Title != null;

        public TagUpdate? For(string name) =>
            Updates.FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What to write besides <paramref name="wantedTags"/> and <paramref name="wantedTitle"/> (the
    /// plan's: null = leave as the file has them). Only Matroska files, the only ones whose tags can
    /// be written.
    /// </summary>
    public static Result Plan(MediaSnapshot source, string path, IReadOnlyList<FileTag>? wantedTags, string? wantedTitle)
    {
        if (source.ContainerType.ToContainerFamily() != ContainerFamily.Matroska)
        {
            return Result.None;
        }

        var baseTags = wantedTags ?? source.GlobalTags;
        var video = source.Tracks.FirstOrDefault(t => t.Type == MediaTrackType.Video);

        // A tag the custom conversion set by hand (changed, added or removed) is the user's.
        var updates = TagUpdates(baseTags, video)
            .Where(u => wantedTags == null || Value(wantedTags, u.Name) == Value(source.GlobalTags, u.Name))
            .ToList();
        var tags = updates.Count > 0 ? Apply(baseTags, updates) : null;

        var finalTags = tags ?? baseTags;
        if (!IsTagged(finalTags))
        {
            return new Result(updates, tags, null, []);
        }

        var currentTitle = source.Title ?? "";
        var title = wantedTitle == null ? FixTitle(currentTitle, finalTags) : null;
        var finalTitle = wantedTitle ?? title?.Value ?? currentTitle;
        return new Result(updates, tags, title, TitleWarnings(finalTitle, finalTags, IsEpisode(path)));
    }

    /// <summary>
    /// Adds the updates to <paramref name="plan"/> (after the profile or the custom conversion filled
    /// it) and returns them, for the log.
    /// </summary>
    public static Result ApplyTo(ConversionPlan plan, MediaSnapshot source, string path)
    {
        var result = Plan(source, path, plan.GlobalTags, plan.Title);
        if (result.Tags != null)
        {
            plan.GlobalTags = result.Tags;
        }

        if (result.Title != null)
        {
            plan.Title = result.Title.Value;
        }

        return result;
    }

    /// <summary>The followed tags that differ from what <paramref name="video"/> is.</summary>
    public static List<TagUpdate> TagUpdates(IReadOnlyList<FileTag> tags, IMediaTrack? video)
    {
        var updates = new List<TagUpdate>();
        if (video == null)
        {
            return updates;
        }

        if (VideoCodecWord(video.Codec) is { } codec)
        {
            var current = Value(tags, VideoCodecTag);
            if (current == null)
            {
                updates.Add(new TagUpdate(VideoCodecTag, null, codec, "the video track's codec"));
            }
            else if (!string.Equals(NormalizeCodec(current), codec, StringComparison.OrdinalIgnoreCase))
            {
                updates.Add(new TagUpdate(VideoCodecTag, current, codec, "the video track's codec"));
            }
        }

        var hdr = Value(tags, HdrFormatTag);
        var wantedHdr = HdrFormat(video);
        if (wantedHdr == null)
        {
            if (!string.IsNullOrWhiteSpace(hdr))
            {
                updates.Add(new TagUpdate(HdrFormatTag, hdr, null, "the video is SDR"));
            }
        }
        else if (string.IsNullOrWhiteSpace(hdr))
        {
            updates.Add(new TagUpdate(HdrFormatTag, hdr, wantedHdr, "read from the video track"));
        }
        else if (!SameHdr(hdr, wantedHdr))
        {
            updates.Add(new TagUpdate(HdrFormatTag, hdr, wantedHdr, "read from the video track"));
        }

        var dv = Value(tags, DvProfileTag);
        var wantedDv = DvProfile(video);
        if (wantedDv == null)
        {
            if (!string.IsNullOrWhiteSpace(dv))
            {
                updates.Add(new TagUpdate(DvProfileTag, dv, null, "the video has no Dolby Vision"));
            }
        }
        else if (string.IsNullOrWhiteSpace(dv))
        {
            updates.Add(new TagUpdate(DvProfileTag, dv, wantedDv, "read from the video track"));
        }
        else if (!SameDv(dv, wantedDv))
        {
            updates.Add(new TagUpdate(DvProfileTag, dv, wantedDv, "read from the video track"));
        }

        // An empty tag counts as missing: say "add" for it. A file neither tool tagged gets nothing added.
        var tagged = IsTagged(tags);
        return updates
            .Select(u => u.Current != null && u.Current.Length == 0 && !u.Removes ? u with { Current = null } : u)
            .Where(u => !(u.Removes && string.IsNullOrEmpty(u.Current)))
            .Where(u => tagged || u.Current != null)
            .ToList();
    }

    /// <summary>
    /// DV_PROFILE as tag_release.py and Ripparr spell it: "7 FEL", "7 MEL", "8", "5" (dovi_tool's
    /// profile, no compatibility suffix). "7" when the layer could not be read. Null without Dolby Vision.
    /// </summary>
    public static string? DvProfile(IMediaTrack video)
    {
        if (string.IsNullOrWhiteSpace(video.DvProfile))
        {
            return null;
        }

        var major = video.DvProfile.Split('.')[0].Trim();
        return major == "7" && !string.IsNullOrWhiteSpace(video.DvLayer) ? $"7 {video.DvLayer}" : major;
    }

    /// <summary>
    /// HDR_FORMAT as tag_release.py writes it (Radarr's dynamic range type, HDR10+ spelled so):
    /// DV HDR10, DV HDR10+, DV HLG, DV SDR, DV, HDR10, HDR10+, HLG. Null for SDR.
    /// </summary>
    public static string? HdrFormat(IMediaTrack video)
    {
        var dolbyVision = !string.IsNullOrWhiteSpace(video.DvProfile);
        var hdr = string.IsNullOrWhiteSpace(video.HdrFormat) ? null : video.HdrFormat;
        if (!dolbyVision)
        {
            return hdr;
        }

        if (hdr != null)
        {
            return $"DV {hdr}";
        }

        // Profile 8.2 has an SDR base layer; profile 5 has none a player could fall back to.
        return video.DvProfile!.Trim() == "8.2" ? "DV SDR" : "DV";
    }

    /// <summary>VIDEO_CODEC's word (tag_release.py's): AVC, HEVC, AV1, VC-1, MPEG2. Null for the others.</summary>
    public static string? VideoCodecWord(string? codec)
    {
        return codec switch
        {
            nameof(VideoCodec.Hevc) => "HEVC",
            nameof(VideoCodec.Avc) => "AVC",
            nameof(VideoCodec.Av1) => "AV1",
            nameof(VideoCodec.Vc1) => "VC-1",
            nameof(VideoCodec.Mpeg2Video) => "MPEG2",
            _ => null
        };
    }

    // Radarr's words for the same codecs, as tag_release.py maps them.
    private static string NormalizeCodec(string value)
    {
        return value.Trim().ToUpperInvariant() switch
        {
            "X264" or "H264" or "H.264" => "AVC",
            "X265" or "H265" or "H.265" => "HEVC",
            "VC1" => "VC-1",
            "MPEG-2" => "MPEG2",
            var other => other
        };
    }

    // Same Dolby Vision and the same base layer. PQ (Radarr's word for HDR without HDR10 metadata)
    // counts as HDR10, and an HDR10+ tag is kept when the scan saw HDR10: the scan decodes only a few
    // frames, and a remux cannot take HDR10+ out of the video.
    private static bool SameHdr(string current, string wanted)
    {
        var (currentDv, currentBase) = SplitHdr(current);
        var (wantedDv, wantedBase) = SplitHdr(wanted);
        if (currentDv != wantedDv)
        {
            return false;
        }

        return currentBase == wantedBase
               || (currentBase == HdrInfo.Hdr10Plus && wantedBase == HdrInfo.Hdr10);
    }

    private static (bool DolbyVision, string? Base) SplitHdr(string value)
    {
        var text = value.Trim();
        var dolbyVision = text.StartsWith("DV", StringComparison.OrdinalIgnoreCase)
                          || text.StartsWith("Dolby Vision", StringComparison.OrdinalIgnoreCase);
        if (dolbyVision)
        {
            text = text.StartsWith("DV", StringComparison.OrdinalIgnoreCase)
                ? text[2..]
                : text["Dolby Vision".Length..];
        }

        var rest = text.Trim().TrimStart(',', '/', '-').Trim().ToUpperInvariant();
        string? hdrBase = rest switch
        {
            "" or "SDR" => null,
            "HDR10+" or "HDR10PLUS" => HdrInfo.Hdr10Plus,
            "HDR10" or "PQ" or "HDR" => HdrInfo.Hdr10,
            "HLG" => HdrInfo.Hlg,
            var other => other
        };
        return (dolbyVision, hdrBase);
    }

    // Same profile number (8 and 8.1 are the same), and the same layer when the scan read one:
    // a "7" from a scan without dovi_tool keeps a tag that says "7 FEL".
    private static bool SameDv(string current, string wanted)
    {
        var have = DvProfileRegex().Match(current);
        var want = DvProfileRegex().Match(wanted);
        if (!have.Success || !want.Success || have.Groups["major"].Value != want.Groups["major"].Value)
        {
            return false;
        }

        var wantedLayer = want.Groups["layer"].Value;
        return wantedLayer.Length == 0
               || string.Equals(have.Groups["layer"].Value, wantedLayer, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^\D*(?<major>\d+)(?:\.\d+)?\W*(?<layer>FEL|MEL)?", RegexOptions.IgnoreCase)]
    private static partial Regex DvProfileRegex();

    /// <summary>The tags with the updates made: values changed in place, removed, or added at the end.</summary>
    public static List<FileTag> Apply(IReadOnlyList<FileTag> tags, IReadOnlyList<TagUpdate> updates)
    {
        var result = tags.Select(t => new FileTag { Name = t.Name, Value = t.Value }).ToList();
        foreach (var update in updates)
        {
            var index = result.FindIndex(t => string.Equals(t.Name, update.Name, StringComparison.OrdinalIgnoreCase));
            if (update.Removes)
            {
                if (index >= 0)
                {
                    result.RemoveAt(index);
                }
            }
            else if (index >= 0)
            {
                result[index].Value = update.Value!;
            }
            else
            {
                result.Add(new FileTag { Name = update.Name, Value = update.Value! });
            }
        }

        return result;
    }

    /// <summary>The value of the tag named <paramref name="name"/> (any case), or null when the file has none.</summary>
    public static string? Value(IReadOnlyList<FileTag> tags, string name)
    {
        return tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    // "Movie Name (YYYY)" with " - Edition" after it, as tag_release.py writes a movie's title.
    [GeneratedRegex(@"^(?<name>.+) \((?<year>\d{4})\)(?: - (?<edition>.+))?$")]
    private static partial Regex MovieTitleRegex();

    /// <summary>
    /// The title with the EDITION tag's edition after the year, when the title is a movie title
    /// ("Movie Name (YYYY) - Edition") whose edition differs. Without an EDITION tag the title stays.
    /// </summary>
    public static TitleUpdate? FixTitle(string title, IReadOnlyList<FileTag> tags)
    {
        var edition = Value(tags, EditionTag)?.Trim();
        var match = MovieTitleRegex().Match(title.Trim());
        if (string.IsNullOrEmpty(edition) || !match.Success)
        {
            return null;
        }

        var wanted = $"{match.Groups["name"].Value} ({match.Groups["year"].Value}) - {edition}";
        return wanted == title ? null : new TitleUpdate(title, wanted, "follows the EDITION tag");
    }

    [GeneratedRegex(@"\bS\d{1,4}E\d{1,4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeRegex();

    // Words of a release or file name that a title never has.
    [GeneratedRegex(@"(\b(2160p|1080p|1080i|720p|576p|480p|x264|x265|h\.?26[45]|HEVC|AVC|BluRay|Blu-ray|BDRemux|REMUX|WEB-?DL|WEBRip|HDTV|DTS-HD|TrueHD)\b)|^\S+\.\S+\.\S+$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseNameRegex();

    /// <summary>True for an episode file (S01E02 in its name).</summary>
    public static bool IsEpisode(string path)
    {
        return EpisodeRegex().IsMatch(Path.GetFileName(path));
    }

    /// <summary>
    /// What looks wrong in the title that goes out, for the user to fix (Radarr/Sonarr write it again
    /// on the next Rename through tag_release.py): empty, a release name, no year, no SxxEyy, or an
    /// edition the EDITION tag does not have.
    /// </summary>
    public static List<string> TitleWarnings(string title, IReadOnlyList<FileTag> tags, bool isEpisode)
    {
        var warnings = new List<string>();
        var text = title.Trim();
        var expected = isEpisode ? "Series Name S01E02 - Episode title" : "Movie Name (YYYY) - Edition";
        if (text.Length == 0)
        {
            warnings.Add($"The file has no title (expected \"{expected}\").");
            return warnings;
        }

        if (ReleaseNameRegex().IsMatch(text))
        {
            warnings.Add($"The title looks like a release or file name (expected \"{expected}\").");
            return warnings;
        }

        if (isEpisode)
        {
            if (!EpisodeRegex().IsMatch(text))
            {
                warnings.Add($"The title has no season and episode number (expected \"{expected}\").");
            }

            return warnings;
        }

        var match = MovieTitleRegex().Match(text);
        if (!match.Success)
        {
            warnings.Add($"The title has no (year) at the end of the name (expected \"{expected}\").");
            return warnings;
        }

        var titleEdition = match.Groups["edition"].Value;
        if (titleEdition.Length > 0 && string.IsNullOrWhiteSpace(Value(tags, EditionTag)))
        {
            warnings.Add($"The title says \"{titleEdition}\" but the file has no EDITION tag.");
        }

        return warnings;
    }
}

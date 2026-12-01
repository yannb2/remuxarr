using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Extensions;

namespace Muxarr.Data.Entities;

public enum TrackReorderStrategy
{
    /// <summary>Preserve original track order from the source file.</summary>
    DontReorder,

    /// <summary>Reorder tracks alphabetically by language name. Source order is kept within a language.</summary>
    Alphabetical,

    /// <summary>
    /// Reorder tracks to match the AllowedLanguages priority list. Source order is kept within a language.
    /// Requires AllowedLanguages to be configured.
    /// </summary>
    MatchLanguagePriority,

    /// <summary>
    /// Sort by the ordered <see cref="TrackSettings.SortKeys"/>, e.g. forced first, then language
    /// priority, then codec order. Source order breaks the remaining ties.
    /// </summary>
    CustomRules
}

/// <summary>One step of the <see cref="TrackReorderStrategy.CustomRules"/> sort, applied in list order.</summary>
public enum TrackSortKey
{
    [Display(Name = "Forced first")]
    ForcedFirst,

    [Display(Name = "Language priority")]
    LanguagePriority,

    [Display(Name = "Codec order")]
    CodecOrder,

    [Display(Name = "SDH last")]
    HearingImpairedLast,

    [Display(Name = "Commentary last")]
    CommentaryLast,

    [Display(Name = "Best quality first")]
    BestQualityFirst
}

/// <summary>
/// A subtitle track's kind for <see cref="TrackSettings.OrderWithinLanguage"/>, as in Ripparr:
/// commentary wins over forced, forced over SDH; anything else is a full track. Special (a
/// sing-along, trivia or other track only its name tells apart) is Remuxarr's own, for ordering.
/// </summary>
public enum SubtitleKind
{
    [Display(Name = "Forced")]
    Forced,

    [Display(Name = "Full")]
    Full,

    [Display(Name = "SDH")]
    Sdh,

    [Display(Name = "Commentary")]
    Commentary,

    /// <summary>Sing-along, trivia, isolated score...: the words in Settings > Processing > Special tracks.</summary>
    [Display(Name = "Special (Sing-Along, Trivia...)")]
    Special
}

/// <summary>The language a profile writes on video tracks.</summary>
public enum VideoLanguageMode
{
    /// <summary>Leave the video track's language as it is.</summary>
    Leave,

    /// <summary>The original language from Radarr/Sonarr, like a Blu-ray disc does.</summary>
    OriginalLanguage,

    /// <summary>"und".</summary>
    Undetermined
}

/// <summary>What a profile does with files in Jellyfin extras folders (featurettes, deleted scenes, ...).</summary>
public enum ExtrasStrategy
{
    /// <summary>Same rules as the main files.</summary>
    Process,

    /// <summary>Names and flags follow the profile, but no track is removed or reordered.</summary>
    KeepAllTracks,

    /// <summary>Not scanned or converted at all.</summary>
    Skip
}

public enum DefaultTrackStrategy
{
    /// <summary>
    /// Preserve original default flags from the source file. No changes made.
    /// </summary>
    DontChange,

    /// <summary>
    /// Commentary, accessibility, and dub tracks are marked as non-default.
    /// All other tracks remain eligible - the player picks based on its own language preferences.
    /// </summary>
    SpecCompliant,

    /// <summary>
    /// Only the first priority language's tracks are marked as default.
    /// Requires AllowedLanguages to be configured for a meaningful priority order.
    /// Use when the player doesn't have language preference settings.
    /// </summary>
    ForceFirstLanguage,

    /// <summary>
    /// Subtitles only: clears the default flag on every track that is not forced, and leaves
    /// forced tracks as they are. A full subtitle never turns itself on.
    /// </summary>
    ForcedOnly,

    /// <summary>
    /// Subtitles only: as <see cref="ForcedOnly"/>, except when the default audio is not in the
    /// first subtitle language and no forced track in that language exists. Then the best full
    /// subtitle in that language becomes the default, so a foreign-language film plays with
    /// subtitles on every player.
    /// </summary>
    ForcedOrForeignAudio
}

public enum TrackFlag
{
    [Display(Name = "SDH")]
    HearingImpaired,

    [Display(Name = "Forced")]
    Forced,

    [Display(Name = "Commentary")]
    Commentary,

    [Display(Name = "AD")]
    VisualImpaired,

    [Display(Name = "Dub")]
    Dub
}

public static class TrackFlagExtensions
{
    public static readonly TrackFlag[] All = Enum.GetValues<TrackFlag>();

    public static bool Matches(this TrackFlag flag, IMediaTrack track)
    {
        return flag switch
        {
            TrackFlag.HearingImpaired => track.IsHearingImpaired,
            TrackFlag.Forced => track.IsForced,
            TrackFlag.Commentary => track.IsCommentary,
            TrackFlag.VisualImpaired => track.IsVisualImpaired,
            TrackFlag.Dub => track.IsDub,
            _ => false
        };
    }
}

public class Profile : AuditableEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Directories { get; set; } = new();
    public bool ClearVideoTrackNames { get; set; }
    public bool ClearFileTitle { get; set; }
    public bool RemoveChapters { get; set; }
    public bool TrimToVideoLength { get; set; }
    public bool SkipHardlinkedFiles { get; set; }

    /// <summary>
    /// Keep the audio and subtitle names each file arrived with, in a hidden
    /// <c>.muxarr-tracks.json</c> next to it and in the database.
    /// </summary>
    public bool BackupTrackNames { get; set; }

    /// <summary>How files in extras folders are treated; see <see cref="ExtrasStrategy"/>.</summary>
    public ExtrasStrategy Extras { get; set; }
    public TrackSettings AudioSettings { get; set; } = new();
    public TrackSettings SubtitleSettings { get; set; } = new();

    /// <summary>
    /// Video track naming. Only <see cref="TrackSettings.StandardizeTrackNames"/>,
    /// <see cref="TrackSettings.TrackNameTemplate"/>, <see cref="TrackSettings.CodecNames"/>
    /// and <see cref="TrackSettings.DolbyVisionTemplate"/> apply; a standardized name wins over <see cref="ClearVideoTrackNames"/>.
    /// </summary>
    public TrackSettings VideoSettings { get; set; } = new();
    public ICollection<MediaFile> MediaFiles { get; set; } = new List<MediaFile>();
}

public class TrackSettings
{
    public bool Enabled { get; set; }
    public List<LanguagePreference> AllowedLanguages { get; set; } = new();
    public bool RemoveCommentary { get; set; }
    public bool RemoveImpaired { get; set; }
    public bool AssumeUndeterminedIsOriginal { get; set; }

    /// <summary>
    /// Controls how the default track flag is assigned. Works independently of track removal.
    /// ForceFirstLanguage requires AllowedLanguages to be configured for a meaningful priority order.
    /// </summary>
    public DefaultTrackStrategy DefaultStrategy { get; set; }

    /// <summary>
    /// Controls whether and how tracks are physically reordered in the output file.
    /// </summary>
    public TrackReorderStrategy ReorderStrategy { get; set; }

    /// <summary>
    /// Audio only: when a language's kept tracks are all TrueHD, DTS or another
    /// format many players cannot decode, also keep its best E-AC-3/AC-3/AAC
    /// track, so those players direct play instead of transcoding.
    /// </summary>
    public bool KeepCompatibilityTrack { get; set; }

    /// <summary>
    /// Subtitles only, Matroska only: when every full subtitle track (not forced, not
    /// commentary) a language keeps is SDH and one of them is PGS, read that track with
    /// Tesseract and add an SRT of it with the SDH text taken out.
    /// </summary>
    public bool AddSrtWithoutSdh { get; set; }

    /// <summary>
    /// Keeps every special track (a name from Settings > Processing > Special tracks: isolated
    /// score, music and effects, sing-along, trivia...) and every track in "No linguistic content"
    /// (zxx), whatever the allowed languages, excluded codecs or "Remove commentary" say.
    /// </summary>
    public bool KeepSpecialTracks { get; set; }

    /// <summary>
    /// With <see cref="AddSrtWithoutSdh"/>: the SDH check on unflagged PGS tracks reads every
    /// caption of the track instead of a sample (minutes per track instead of seconds).
    /// </summary>
    public bool CheckSdhWholeTrack { get; set; }

    public bool StandardizeTrackNames { get; set; }
    public string TrackNameTemplate { get; set; } = string.Empty;
    public Dictionary<TrackFlag, string> TrackNameOverrides { get; set; } = new();

    /// <summary>The default template and every flag override: the templates that can have named a track.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> NameTemplates =>
        new[] { TrackNameTemplate }.Concat(TrackNameOverrides.Values)
            .Concat(TrackNameOverrides.TryGetValue(TrackFlag.Commentary, out var commentary) && !string.IsNullOrWhiteSpace(commentary)
                ? [WithSdh(commentary)]
                : [])
            .Where(t => !string.IsNullOrWhiteSpace(t));

    /// <summary>
    /// Words the {codec} placeholder writes, keyed by the detected codec label
    /// ("TrueHD", "TrueHD Atmos", "AC-3"). A missing or empty entry keeps the
    /// built-in name. Resolved by <see cref="Muxarr.Core.Extensions.CodecNames"/>.
    /// </summary>
    public Dictionary<string, string> CodecNames { get; set; } = new();

    /// <summary>
    /// Video only: what {dv} writes, with {dvprofile} and {dvlayer}. Empty uses
    /// <see cref="Muxarr.Core.Extensions.HdrInfo.DefaultDolbyVisionTemplate"/>
    /// ("Dolby Vision Profile 7 FEL").
    /// </summary>
    public string DolbyVisionTemplate { get; set; } = string.Empty;

    /// <summary>Video only: the language written on video tracks.</summary>
    public VideoLanguageMode VideoLanguage { get; set; }

    /// <summary>
    /// Sort steps for <see cref="TrackReorderStrategy.CustomRules"/>, first one wins.
    /// Empty means <see cref="DefaultSortKeys"/>.
    /// </summary>
    public List<TrackSortKey> SortKeys { get; set; } = [];

    /// <summary>Subtitle codecs in the order <see cref="TrackSortKey.CodecOrder"/> places them. Unlisted codecs go last.</summary>
    public List<SubtitleCodec> SubtitleCodecOrder { get; set; } = [];

    /// <summary>Audio codecs in the order <see cref="TrackSortKey.CodecOrder"/> places them. Unlisted codecs go last.</summary>
    public List<AudioCodec> AudioCodecOrder { get; set; } = [];

    public static readonly IReadOnlyList<TrackSortKey> DefaultSortKeys =
        [TrackSortKey.ForcedFirst, TrackSortKey.LanguagePriority, TrackSortKey.CodecOrder];

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<TrackSortKey> EffectiveSortKeys =>
        SortKeys.Count > 0 ? SortKeys.Distinct().ToList() : DefaultSortKeys;
    /// <summary>
    /// Subtitles only, with <see cref="TrackReorderStrategy.Alphabetical"/> or
    /// <see cref="TrackReorderStrategy.MatchLanguagePriority"/>: within a language, sort by kind in
    /// <see cref="SubtitleKindOrder"/>, then text or pictures first, then the file's order (Ripparr's
    /// "Order within a language"). Off keeps the file's order within a language.
    /// </summary>
    public bool OrderWithinLanguage { get; set; }

    /// <summary>Kinds in the order <see cref="OrderWithinLanguage"/> places them. Empty or partial: see <see cref="EffectiveKindOrder"/>.</summary>
    public List<SubtitleKind> SubtitleKindOrder { get; set; } = [];

    /// <summary>With <see cref="OrderWithinLanguage"/>: a text track (SRT, ASS...) goes before a picture track (PGS, VobSub) of the same kind.</summary>
    public bool TextBeforePictures { get; set; }

    public static readonly IReadOnlyList<SubtitleKind> DefaultKindOrder =
        [SubtitleKind.Forced, SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Special, SubtitleKind.Commentary];

    /// <summary>
    /// The profile's kinds, any missing one added at the end. Special, new in 1.15.0, goes right
    /// before Commentary in an order saved without it, where special tracks sorted until then.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<SubtitleKind> EffectiveKindOrder
    {
        get
        {
            var kinds = SubtitleKindOrder.Distinct().ToList();
            if (kinds.Count > 0 && !kinds.Contains(SubtitleKind.Special) && kinds.IndexOf(SubtitleKind.Commentary) is var at and >= 0)
            {
                kinds.Insert(at, SubtitleKind.Special);
            }

            return kinds.Concat(DefaultKindOrder.Except(kinds)).ToList();
        }
    }

    public bool ExcludeCodecs { get; set; }
    public List<SubtitleCodec> ExcludedCodecs { get; set; } = [];
    public List<AudioCodec> ExcludedAudioCodecs { get; set; } = [];

    /// <summary>
    /// Finds the first flag-specific override that applies to the track.
    /// Flags are checked in enum order (SDH > Forced > Commentary > AD).
    /// Empty-string entries count as "no override" (user cleared the box).
    /// A commentary that is also SDH (a transcript of the commentary with sound labels) is a
    /// commentary first: it takes the Commentary override, with "(SDH)" added (<see cref="WithSdh"/>).
    /// </summary>
    public bool TryGetMatchingOverride(IMediaTrack track, out string template)
    {
        if (track is { IsCommentary: true, IsHearingImpaired: true }
            && TrackNameOverrides.TryGetValue(TrackFlag.Commentary, out var commentary)
            && !string.IsNullOrEmpty(commentary))
        {
            template = WithSdh(commentary);
            return true;
        }

        // No Commentary override: the SDH one, with "(Commentary)" after its "(SDH)".
        if (track is { IsCommentary: true, IsHearingImpaired: true }
            && TrackNameOverrides.TryGetValue(TrackFlag.HearingImpaired, out var sdh)
            && !string.IsNullOrEmpty(sdh))
        {
            var bracket = sdh.IndexOf("(SDH)", StringComparison.OrdinalIgnoreCase);
            template = bracket >= 0 ? sdh.Insert(bracket + "(SDH)".Length, " (Commentary)") : sdh + " (Commentary)";
            return true;
        }

        foreach (var flag in TrackFlagExtensions.All)
        {
            if (flag.Matches(track)
                && TrackNameOverrides.TryGetValue(flag, out var overrideTemplate)
                && !string.IsNullOrEmpty(overrideTemplate))
            {
                template = overrideTemplate;
                return true;
            }
        }

        template = string.Empty;
        return false;
    }

    /// <summary>
    /// The Commentary override for a commentary that is also SDH: "(SDH)" right after {language},
    /// the way the SDH override writes it, so "{language} (Commentary) - {codec}" gives
    /// "English (SDH) (Commentary) - PGS" ("English (SDH) (Commentary #1) - PGS" once numbered).
    /// A template without {language} gets "(SDH)" at the end.
    /// </summary>
    public static string WithSdh(string commentaryTemplate)
    {
        var at = commentaryTemplate.IndexOf("{language}", StringComparison.OrdinalIgnoreCase);
        return at >= 0
            ? commentaryTemplate.Insert(at + "{language}".Length, " (SDH)")
            : commentaryTemplate + " (SDH)";
    }

    /// <summary>
    /// Returns the first matching flag-specific override, or the default template.
    /// </summary>
    public string ResolveTemplate(IMediaTrack track)
    {
        return TryGetMatchingOverride(track, out var overrideTemplate) ? overrideTemplate : TrackNameTemplate;
    }
}

public class ProfileConfiguration : AuditEntityConfiguration<Profile>
{
    public override void Configure(EntityTypeBuilder<Profile> builder)
    {
        base.Configure(builder);

        builder.ToTable(nameof(Profile));
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .IsRequired();

        builder.Property(e => e.ClearVideoTrackNames)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.ClearFileTitle)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.RemoveChapters)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.TrimToVideoLength)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.SkipHardlinkedFiles)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.BackupTrackNames)
            .IsRequired()
            .HasDefaultValue(false);

        // Existing rows get "Process" from the migration; new ones from the CLR default.
        builder.Property(e => e.Extras)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.AudioSettings)
            .HasJsonConversion();

        builder.Property(e => e.SubtitleSettings)
            .HasJsonConversion();

        builder.Property(e => e.VideoSettings)
            .HasJsonConversion();
    }
}

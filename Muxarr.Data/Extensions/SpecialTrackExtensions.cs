using Muxarr.Core.MkvToolNix;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;

namespace Muxarr.Data.Extensions;

/// <summary>
/// Tracks MKV has no flag for (an isolated score, a sing-along or trivia track): what their name
/// says, from the word list in Settings > Processing. They keep the word through the naming
/// templates, never become the default track, never count as their language being there, are
/// kept past a language's track limit, and skip the SDH, commentary and "few captions" checks.
/// </summary>
public static class SpecialTrackExtensions
{
    /// <summary>
    /// "Trivia", "Isolated Score"... from the track's name, or from the name it arrived with
    /// when an earlier remux's template dropped the word. Null for an ordinary track.
    /// </summary>
    public static string? SpecialLabel(this IMediaTrack track)
    {
        return SpecialTrackWords.Label(track.Name)
               ?? (track is TrackSnapshot { OriginalName: { } original } ? SpecialTrackWords.Label(original) : null);
    }

    public static bool IsSpecial(this IMediaTrack track) => track.SpecialLabel() != null;

    /// <summary>
    /// The track's language is "No linguistic content" (zxx): what a disc tags an isolated score or a
    /// music and effects track with, even when its name says nothing.
    /// </summary>
    public static bool HasNoLanguage(this IMediaTrack track) =>
        string.Equals(track.LanguageCode, "zxx", StringComparison.OrdinalIgnoreCase)
        || string.Equals(track.LanguageName, "No linguistic content", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the profile's "Keep special tracks" keeps: a special name, or no linguistic content.</summary>
    public static bool IsKeptAsSpecial(this IMediaTrack track) => track.IsSpecial() || track.HasNoLanguage();
}

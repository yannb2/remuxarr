using Arrkit.Tracks;

namespace Muxarr.Core.MkvToolNix;

/// <summary>
/// The special-track word list in use (Settings > Processing > Special tracks): tracks MKV has
/// no flag for, such as an isolated score, a sing-along or a trivia track. Loaded at startup and
/// when the settings are saved; the arrkit defaults until then.
/// </summary>
public static class SpecialTrackWords
{
    private static IReadOnlyList<SpecialTrackKind> _kinds = SpecialTracks.Defaults;

    public static IReadOnlyList<SpecialTrackKind> Kinds => Volatile.Read(ref _kinds);

    /// <summary>Uses the settings text. Null means the defaults; an empty box means no special tracks.</summary>
    public static void Load(string? text)
    {
        Volatile.Write(ref _kinds, text == null ? SpecialTracks.Defaults : SpecialTracks.Parse(text));
    }

    /// <summary>The label of the kind a track name says, or null: "Isolated Score" for "Score Only - DTS-HD MA 5.1".</summary>
    public static string? Label(string? name) => SpecialTracks.Find(name, Kinds)?.Label;
}

using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>
/// The subtitle order warning says which track moves, by number and name, and special tracks
/// (sing-along) are a kind of their own in "Order within a language".
/// </summary>
[TestClass]
public class SubtitleOrderMessageTests
{
    private const string Pgs = nameof(SubtitleCodec.Pgs);

    private static TrackSettings Settings(List<SubtitleKind>? kinds = null) => new()
    {
        Enabled = false,
        ReorderStrategy = TrackReorderStrategy.MatchLanguagePriority,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")), new LanguagePreference(IsoLanguage.Find("French"))],
        OrderWithinLanguage = true,
        SubtitleKindOrder = kinds ?? []
    };

    // Yann's disc: the English SDH track comes after the commentaries in the file.
    private static MediaFile Disc() => MakeFile("English", Video(0),
        Sub(5, "English", Pgs, trackName: "English - PGS"),
        Sub(6, "English", Pgs, trackName: "English (Sing-Along) - PGS"),
        Sub(7, "English", Pgs, commentary: true, trackName: "English (Commentary #1) - PGS"),
        Sub(8, "English", Pgs, commentary: true, trackName: "English (Commentary #2) - PGS"),
        Sub(9, "English", Pgs, hi: true, trackName: "English (SDH) - PGS"));

    [TestMethod]
    public void Message_NamesTheTrackThatMoves()
    {
        var file = Disc();

        var issue = file.MetadataIssues(MakeProfile(subtitle: Settings())).Single(i => i.What == "Subtitle order");

        StringAssert.Contains(issue.Detail, "#9 \"English (SDH) - PGS\" moves from 5th to 2nd");
        Assert.IsFalse(issue.Detail.Contains("#6"), "the tracks that keep their order are not listed: " + issue.Detail);
    }

    [TestMethod]
    public void OrderChange_FewestMoves()
    {
        var originals = new Dictionary<int, TrackSnapshot>();
        var target = new[] { 1, 4, 2, 3 }.Select(i => new TrackPlan { Index = i, Type = MediaTrackType.Subtitles, Name = $"T{i}" }).ToList();

        var text = MediaFileExtensions.OrderChange(target, originals);

        StringAssert.Contains(text, "#4 \"T4\" moves from 4th to 2nd");
        Assert.IsFalse(text.Contains("#2 ") || text.Contains("#3 "), text);
    }

    [TestMethod]
    public void SpecialIsItsOwnKind_PlaceableBeforeSdh()
    {
        var tracks = Disc().Snapshot.Tracks.Where(t => t.Type == MediaTrackType.Subtitles).ToList();

        var byDefault = tracks.GetAllowedTracks(Settings(), "English").Select(t => t.Index).ToList();
        CollectionAssert.AreEqual(new[] { 5, 9, 6, 7, 8 }, byDefault, "default: SDH, then special, then commentary");

        var specialFirst = tracks.GetAllowedTracks(
            Settings([SubtitleKind.Forced, SubtitleKind.Full, SubtitleKind.Special, SubtitleKind.Sdh, SubtitleKind.Commentary]), "English");
        CollectionAssert.AreEqual(new[] { 5, 6, 9, 7, 8 }, specialFirst.Select(t => t.Index).ToList());
    }

    [TestMethod]
    public void AnOrderSavedBeforeSpecial_PutsItBeforeCommentary()
    {
        var saved = Settings([SubtitleKind.Commentary, SubtitleKind.Forced, SubtitleKind.Full, SubtitleKind.Sdh]);

        CollectionAssert.AreEqual(
            new[] { SubtitleKind.Special, SubtitleKind.Commentary, SubtitleKind.Forced, SubtitleKind.Full, SubtitleKind.Sdh },
            saved.EffectiveKindOrder);
        CollectionAssert.AreEqual(TrackSettings.DefaultKindOrder.ToList(), Settings().EffectiveKindOrder);
    }
}

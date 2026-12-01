using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>
/// A subtitle track that is both SDH and a commentary (a transcript of the commentary with sound
/// labels): a commentary first, named with both words, kept by "Remove SDH".
/// </summary>
[TestClass]
public class SdhCommentaryTests
{
    private const string Pgs = nameof(SubtitleCodec.Pgs);

    // Yann's subtitle templates.
    private static TrackSettings Subtitles(bool removeSdh = false, bool commentaryOverride = true) => new()
    {
        Enabled = true,
        RemoveImpaired = removeSdh,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English"))],
        StandardizeTrackNames = true,
        TrackNameTemplate = "{language} {dub} - {codec}",
        TrackNameOverrides = commentaryOverride
            ? new Dictionary<TrackFlag, string>
            {
                [TrackFlag.HearingImpaired] = "{language} (SDH) - {codec}",
                [TrackFlag.Forced] = "{language} (Forced) - {codec}",
                [TrackFlag.Commentary] = "{language} (Commentary) - {description} - {codec}"
            }
            : new Dictionary<TrackFlag, string> { [TrackFlag.HearingImpaired] = "{language} (SDH) - {codec}" }
    };

    private static string? NameOf(MediaFile file, TrackSettings settings, int index) =>
        file.BuildTargetFromProfile(MakeProfile(subtitle: settings)).Tracks.Single(t => t.Index == index).Name;

    [TestMethod]
    public void YannsTrack39_KeepsBothWords()
    {
        var file = MakeFile("English", Video(0),
            Sub(38, "English", Pgs, hi: true, trackName: "English (SDH)"),
            Sub(39, "English", Pgs, hi: true, commentary: true, trackName: "English (SDH) (Commentary)"));

        Assert.AreEqual("English (SDH) (Commentary) - PGS", NameOf(file, Subtitles(), 39));
        Assert.AreEqual("English (SDH) - PGS", NameOf(file, Subtitles(), 38));
    }

    [TestMethod]
    public void NumberedSdhCommentaries_KeepTheirNumbers()
    {
        var file = MakeFile("English", Video(0),
            Sub(1, "English", Pgs, hi: true, commentary: true, trackName: "English (SDH) (Commentary #1)"),
            Sub(2, "English", Pgs, hi: true, commentary: true, trackName: "English (SDH) (Commentary #2)"));

        var names = file.BuildTargetFromProfile(MakeProfile(subtitle: Subtitles())).Tracks
            .Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Name).ToList();

        Assert.AreEqual("English (SDH) (Commentary #1) - PGS | English (SDH) (Commentary #2) - PGS", string.Join(" | ", names));
    }

    [TestMethod]
    public void TheNameIsStable_NoMetadataIssue()
    {
        var file = MakeFile("English", Video(0),
            Sub(1, "English", Pgs, trackName: "English - PGS"),
            Sub(2, "English", Pgs, hi: true, commentary: true, trackName: "English (SDH) (Commentary) - PGS"));

        var issues = file.MetadataIssues(MakeProfile(subtitle: Subtitles()));

        Assert.IsFalse(issues.Any(i => i.TrackIndex == 2), string.Join("; ", issues));
    }

    [TestMethod]
    public void WithoutACommentaryOverride_TheSdhOneSaysCommentaryToo()
    {
        var file = MakeFile("English", Video(0),
            Sub(1, "English", Pgs, hi: true, commentary: true, trackName: "English (SDH) (Commentary)"));

        Assert.AreEqual("English (SDH) (Commentary) - PGS", NameOf(file, Subtitles(commentaryOverride: false), 1));
    }

    [TestMethod]
    public void RemoveSdh_LeavesTheCommentary()
    {
        var file = MakeFile("English", Video(0),
            Sub(1, "English", Pgs),
            Sub(2, "English", Pgs, hi: true),
            Sub(3, "English", Pgs, hi: true, commentary: true));

        var kept = file.BuildTargetFromProfile(MakeProfile(subtitle: Subtitles(removeSdh: true))).Tracks
            .Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToList();

        CollectionAssert.AreEqual(new[] { 1, 3 }, kept);
    }
}

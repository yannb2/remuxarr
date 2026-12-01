using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using Muxarr.Web.Services;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

// "Order within a language" for subtitles, as in Ripparr.
[TestClass]
public class OrderWithinLanguageTests
{
    private const string Pgs = nameof(SubtitleCodec.Pgs);
    private const string Srt = nameof(SubtitleCodec.Srt);

    private static TrackSettings Settings(bool on = true, TrackReorderStrategy strategy = TrackReorderStrategy.MatchLanguagePriority,
        bool textFirst = false, List<SubtitleKind>? kinds = null) => new()
    {
        Enabled = false,
        ReorderStrategy = strategy,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")), new LanguagePreference(IsoLanguage.Find("French"))],
        OrderWithinLanguage = on,
        TextBeforePictures = textFirst,
        SubtitleKindOrder = kinds ?? []
    };

    private static string Describe(IEnumerable<TrackSnapshot> tracks) =>
        string.Join(", ", tracks.Select(t => $"{t.LanguageName[..2]} {t.GetSubtitleKind()} {t.Codec}"));

    private static List<TrackSnapshot> Disc() =>
    [
        Sub(1, "English", Pgs, hi: true),
        Sub(2, "French", Pgs),
        Sub(3, "English", Pgs, forced: true),
        Sub(4, "English", Pgs, commentary: true),
        Sub(5, "English", Srt)
    ];

    [TestMethod]
    public void On_SortsByKindWithinEachLanguage_FullSrtBeforeSdh()
    {
        var result = Disc().GetAllowedTracks(Settings(), "English");

        Assert.AreEqual("En Forced Pgs, En Full Srt, En Sdh Pgs, En Commentary Pgs, Fr Full Pgs", Describe(result));
    }

    [TestMethod]
    public void On_AlsoWithAlphabetical()
    {
        var result = Disc().GetAllowedTracks(Settings(strategy: TrackReorderStrategy.Alphabetical), "English");

        Assert.AreEqual("En Forced Pgs, En Full Srt, En Sdh Pgs, En Commentary Pgs, Fr Full Pgs", Describe(result));
    }

    [TestMethod]
    public void Off_KeepsTheFilesOrderWithinALanguage()
    {
        var result = Disc().GetAllowedTracks(Settings(on: false), "English");

        Assert.AreEqual("En Sdh Pgs, En Forced Pgs, En Commentary Pgs, En Full Srt, Fr Full Pgs", Describe(result));
    }

    [TestMethod]
    public void NoReorder_IgnoresTheSetting()
    {
        var result = Disc().GetAllowedTracks(Settings(strategy: TrackReorderStrategy.DontReorder), "English");

        Assert.AreEqual("En Sdh Pgs, Fr Full Pgs, En Forced Pgs, En Commentary Pgs, En Full Srt", Describe(result));
    }

    [TestMethod]
    public void TextBeforePictures_PutsTheSrtFirstWithinAKind()
    {
        List<TrackSnapshot> tracks = [Sub(1, "English", Pgs), Sub(2, "English", Srt)];

        Assert.AreEqual("En Full Pgs, En Full Srt", Describe(tracks.GetAllowedTracks(Settings(), null)));
        Assert.AreEqual("En Full Srt, En Full Pgs", Describe(tracks.GetAllowedTracks(Settings(textFirst: true), null)));
    }

    [TestMethod]
    public void KindOrder_FollowsTheProfile_MissingKindsGoLast()
    {
        var settings = Settings(kinds: [SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Forced]);

        CollectionAssert.AreEqual(new[] { SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Forced, SubtitleKind.Special, SubtitleKind.Commentary },
            settings.EffectiveKindOrder);
        Assert.AreEqual("En Full Srt, En Sdh Pgs, En Forced Pgs, En Commentary Pgs, Fr Full Pgs",
            Describe(Disc().GetAllowedTracks(settings, "English")));
    }

    [TestMethod]
    public void Audio_IsNotSortedByKind()
    {
        List<TrackSnapshot> tracks = [Audio(1, "English", "Aac", 2, true), Audio(2, "English", "TrueHd", 8)];

        var result = tracks.GetAllowedTracks(Settings(), "English");

        Assert.AreEqual(1, result[0].Index, "the commentary stays first: kinds are for subtitles");
    }

    [TestMethod]
    public void SdhFreeSrt_IsPlacedBeforeTheSdhTrack_WhenOn()
    {
        MediaFile File(bool on)
        {
            var file = MakeFile("English", Video(0), Audio(1),
                Sub(2, "English", Pgs, forced: true), Sub(3, "English", Pgs, hi: true));
            file.Snapshot.ContainerType = "Matroska";
            file.Profile = MakeProfile(subtitle: new TrackSettings
            {
                Enabled = true,
                AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English"))],
                ReorderStrategy = TrackReorderStrategy.MatchLanguagePriority,
                AddSrtWithoutSdh = true,
                OrderWithinLanguage = on
            });
            return file;
        }

        var on = File(true);
        var found = SdhFreeSrt.Find(on, on.BuildTargetFromProfile(on.Profile!), on.Profile).Single();
        Assert.AreEqual(3, found.BeforeIndex, "a Full SRT goes before the SDH picture track");

        var off = File(false);
        found = SdhFreeSrt.Find(off, off.BuildTargetFromProfile(off.Profile!), off.Profile).Single();
        Assert.AreEqual(-1, found.BeforeIndex, "off: after the file's own tracks");
    }
}

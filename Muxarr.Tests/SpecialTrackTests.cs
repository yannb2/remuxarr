using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>
/// Tracks MKV has no flag for (isolated score, sing-along, trivia): the name keeps the word, the
/// profile keeps the track, and the checks leave it alone. Uses the default word list.
/// </summary>
[TestClass]
public class SpecialTrackTests
{
    [TestMethod]
    public void Name_TemplateWithoutDescription_PutsTheWordAfterTheLanguage_AndConverges()
    {
        var track = Sub(3, codec: nameof(SubtitleCodec.Pgs), trackName: "Trivia Track");
        const string template = "{language} - {codec}";

        var first = track.ApplyTrackNameTemplate(template);
        track.Name = first;
        var second = track.ApplyTrackNameTemplate(template);

        Assert.AreEqual("English (Trivia) - PGS", first);
        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public void Name_ReleaseName_AddsTheLabel()
    {
        var track = Audio(2, codec: nameof(AudioCodec.Ac3), channels: 2, trackName: "Score Only - Dolby Digital 2.0");

        var name = track.ApplyTrackNameTemplate("{language} - {codec} {channels}");

        Assert.AreEqual("English (Isolated Score) - AC-3 2.0", name);
    }

    [TestMethod]
    [DataRow("English", "Sing-Along", "English (Sing-Along) - PGS")]
    [DataRow("French (Canada)", "Sing-Along", "French (Canada) (Sing-Along) - PGS")]
    [DataRow("English", "English - PGS (Sing-Along)", "English (Sing-Along) - PGS")] // what 1.13.0 wrote
    [DataRow("French (Canada)", "French (Canada) - PGS (Sing-Along)", "French (Canada) (Sing-Along) - PGS")]
    [DataRow("English", "English (Trivia)", "English (Trivia) - PGS")]
    public void Name_SpecialWordAfterTheLanguage(string language, string name, string expected)
    {
        const string template = "{language} {dub} - {codec}";
        var track = Sub(3, language, nameof(SubtitleCodec.Pgs), trackName: name);

        var first = track.ApplyTrackNameTemplate(template);
        track.Name = first;

        Assert.AreEqual(expected, first);
        Assert.AreEqual(first, track.ApplyTrackNameTemplate(template), "stable on a rerun");
    }

    [TestMethod]
    public void Name_TypedDescription_GoesAfterTheLanguage()
    {
        var track = Sub(3, codec: nameof(SubtitleCodec.Pgs), trackName: "English - PGS");

        Assert.AreEqual("English (Trivia) - PGS", track.ApplyTrackNameTemplate("{language} - {codec}", description: "Trivia"));
    }

    [TestMethod]
    public void Name_DescriptionTemplate_GetsTheLabel_WhenTheNameWasLostBefore()
    {
        // An earlier remux's template dropped the word; the name the file arrived with still has it.
        var track = Audio(2, codec: nameof(AudioCodec.Ac3), channels: 2, trackName: "English - AC-3 2.0");
        track.OriginalName = "Isolated Score";
        const string template = "{language} - {codec} {channels} ({description})";

        var first = track.ApplyTrackNameTemplate(template, namedBy: ["{language} - {codec} {channels}"]);
        track.Name = first;
        var second = track.ApplyTrackNameTemplate(template);

        Assert.AreEqual("English - AC-3 2.0 (Isolated Score)", first);
        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public void Name_OrdinaryTrack_Unchanged()
    {
        var track = Audio(1, codec: nameof(AudioCodec.TrueHd), channels: 8, trackName: "English - TrueHD 7.1");

        Assert.AreEqual("English - TrueHD 7.1", track.ApplyTrackNameTemplate("{language} - {codec} {channels}"));
    }

    // Corpse Bride (2005): the isolated score is tagged "No linguistic content", a language no profile lists.
    private static MediaFile CorpseBride(string scoreName = "Isolated Score - Dolby AC-3 5.1") => MakeFile("English",
        Video(0),
        Audio(1, "English", nameof(AudioCodec.TrueHd), 8),
        Audio(2, "English", nameof(AudioCodec.Eac3), 6),
        Audio(3, "No linguistic content", nameof(AudioCodec.Ac3), 6, trackName: scoreName),
        Audio(4, "French", nameof(AudioCodec.Ac3), 6, trackName: "Isolated Score"),
        Audio(5, "German", nameof(AudioCodec.Ac3), 6));

    private static Profile EnglishOnly(bool keepSpecial, bool excludeAc3 = false) => MakeProfile(audio: new TrackSettings
    {
        Enabled = true,
        KeepSpecialTracks = keepSpecial,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English"))],
        ExcludeCodecs = excludeAc3,
        ExcludedAudioCodecs = excludeAc3 ? [AudioCodec.Ac3] : []
    });

    [TestMethod]
    public void KeepSpecialTracks_Off_ANoLanguageScoreIsDropped()
    {
        var kept = CorpseBride().BuildTargetFromProfile(EnglishOnly(false)).Tracks.Select(t => t.Index).ToList();

        CollectionAssert.DoesNotContain(kept, 3);
    }

    [TestMethod]
    public void KeepSpecialTracks_KeepsThemWhateverTheLanguageOrCodec()
    {
        var kept = CorpseBride().BuildTargetFromProfile(EnglishOnly(true, excludeAc3: true)).Tracks.Select(t => t.Index).ToList();

        CollectionAssert.IsSubsetOf(new[] { 1, 2, 3, 4 }, kept, "the score in zxx, and a special name in a language the profile drops");
        CollectionAssert.DoesNotContain(kept, 5, "an ordinary track in another language still goes");
    }

    [TestMethod]
    public void KeepSpecialTracks_NoLinguisticContentWithoutAName()
    {
        var file = CorpseBride(scoreName: "");

        var kept = file.BuildTargetFromProfile(EnglishOnly(true)).Tracks.Select(t => t.Index).ToList();

        CollectionAssert.Contains(kept, 3, "zxx is how discs tag a score, name or not");
    }

    [TestMethod]
    public void Profile_KeepsSpecialTracksOverTheLimit()
    {
        var file = MakeFile("English",
            Video(0),
            Audio(1, "English", nameof(AudioCodec.TrueHd), 8),
            Audio(2, "English", nameof(AudioCodec.Ac3), 6),
            Audio(3, "English", nameof(AudioCodec.Ac3), 2, trackName: "Isolated Score"),
            Sub(4, "English", nameof(SubtitleCodec.Pgs)),
            Sub(5, "English", nameof(SubtitleCodec.Pgs), trackName: "Sing-Along"));
        var profile = MakeProfile(
            audio: new TrackSettings
            {
                Enabled = true,
                AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")) { MaxTracks = 1 }]
            },
            subtitle: new TrackSettings
            {
                Enabled = true,
                AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")) { MaxTracks = 1 }]
            });

        var kept = file.BuildTargetFromProfile(profile).Tracks.Select(t => t.Index).ToList();

        CollectionAssert.Contains(kept, 1, "the best main track");
        CollectionAssert.DoesNotContain(kept, 2, "the limit still applies to ordinary tracks");
        CollectionAssert.Contains(kept, 3, "the isolated score is not another copy of the dialogue");
        CollectionAssert.Contains(kept, 4);
        CollectionAssert.Contains(kept, 5, "the sing-along stays too");
    }

    [TestMethod]
    public void Profile_SpecialTrackIsNeverDefault()
    {
        var file = MakeFile("English",
            Video(0),
            Audio(1, "English", nameof(AudioCodec.Ac3), 2, trackName: "Music & Effects"),
            Audio(2, "English", nameof(AudioCodec.TrueHd), 8));
        var profile = MakeProfile(audio: new TrackSettings
        {
            Enabled = true,
            AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English"))],
            DefaultStrategy = DefaultTrackStrategy.ForceFirstLanguage
        });

        var audio = file.BuildTargetFromProfile(profile).Tracks.Where(t => t.Type == MediaTrackType.Audio).ToList();

        Assert.IsFalse(audio.Single(t => t.Index == 1).IsDefault ?? false);
        Assert.IsTrue(audio.Single(t => t.Index == 2).IsDefault ?? false);
    }

    [TestMethod]
    public void Checks_StereoScoreAfterTheMainTrack_IsNotCommentaryOrAd()
    {
        var tracks = new List<TrackSnapshot>
        {
            Audio(1, "English", nameof(AudioCodec.Eac3), 6),
            Audio(2, "English", nameof(AudioCodec.Ac3), 2, trackName: "Isolated Score"),
            Audio(3, "English", nameof(AudioCodec.Ac3), 2)
        };

        var unsure = TrackQualityScorer.CommentaryOrAudioDescription(tracks);

        CollectionAssert.AreEquivalent(new[] { 3 }, unsure.ToArray());
    }
}

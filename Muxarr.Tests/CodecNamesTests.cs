using Muxarr.Core.Extensions;
using Muxarr.Core.MkvToolNix;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

[TestClass]
public class CodecNamesTests
{
    // --- Detection from the ffprobe profile ---

    [TestMethod]
    [DataRow("Dolby TrueHD + Dolby Atmos", AudioFeature.Atmos)]
    [DataRow("Dolby Digital Plus + Dolby Atmos", AudioFeature.Atmos)]
    [DataRow("DTS-HD MA + DTS:X", AudioFeature.DtsX)]
    [DataRow("DTS-HD MA + DTS:X IMAX", AudioFeature.DtsX)]
    [DataRow("DTS-HD MA", AudioFeature.None)]
    [DataRow("LC", AudioFeature.None)]
    [DataRow("", AudioFeature.None)]
    [DataRow(null, AudioFeature.None)]
    public void ParseAudioFeature_ReadsFfprobeProfile(string? profile, AudioFeature expected)
    {
        Assert.AreEqual(expected, AudioFeatureExtensions.ParseAudioFeature(profile));
    }

    // --- Labels and custom names ---

    [TestMethod]
    public void Label_AddsAtmosToTheCoreCodec()
    {
        Assert.AreEqual("TrueHD Atmos", CodecNames.Label(Atmos(nameof(AudioCodec.TrueHd))));
        Assert.AreEqual("E-AC-3 Atmos", CodecNames.Label(Atmos(nameof(AudioCodec.Eac3))));
        Assert.AreEqual("TrueHD", CodecNames.Label(Audio(codec: nameof(AudioCodec.TrueHd))));
    }

    [TestMethod]
    public void Label_DtsX()
    {
        var track = Audio(codec: nameof(AudioCodec.DtsHdMa));
        track.AudioFeature = AudioFeature.DtsX;

        Assert.AreEqual("DTS:X", CodecNames.Label(track));
    }

    [TestMethod]
    public void Resolve_NoCustomNames_KeepsBuiltInLabel()
    {
        Assert.AreEqual("AC-3", CodecNames.Resolve(Audio(codec: nameof(AudioCodec.Ac3)), null));
        Assert.AreEqual("TrueHD Atmos", CodecNames.Resolve(Atmos(nameof(AudioCodec.TrueHd)), new Dictionary<string, string>()));
    }

    [TestMethod]
    public void Resolve_FullLabelWins()
    {
        var names = new Dictionary<string, string>
        {
            ["TrueHD"] = "Dolby TrueHD",
            ["TrueHD Atmos"] = "Dolby TrueHD with Atmos"
        };

        Assert.AreEqual("Dolby TrueHD with Atmos", CodecNames.Resolve(Atmos(nameof(AudioCodec.TrueHd)), names));
        Assert.AreEqual("Dolby TrueHD", CodecNames.Resolve(Audio(codec: nameof(AudioCodec.TrueHd)), names));
    }

    [TestMethod]
    public void Resolve_AtmosFallsBackToCoreNamePlusAtmos()
    {
        var names = new Dictionary<string, string> { ["E-AC-3"] = "Dolby EAC3" };

        Assert.AreEqual("Dolby EAC3 Atmos", CodecNames.Resolve(Atmos(nameof(AudioCodec.Eac3)), names));
    }

    [TestMethod]
    public void Resolve_IgnoresCaseAndBlankEntries()
    {
        var names = new Dictionary<string, string> { ["ac-3"] = "Dolby AC-3", ["AAC"] = "  " };

        Assert.AreEqual("Dolby AC-3", CodecNames.Resolve(Audio(codec: nameof(AudioCodec.Ac3)), names));
        Assert.AreEqual("AAC", CodecNames.Resolve(Audio(codec: nameof(AudioCodec.Aac)), names));
    }

    [TestMethod]
    public void Labels_Audio_ListsAtmosAfterItsCodec()
    {
        var labels = CodecNames.Labels(MediaTrackType.Audio).ToList();

        Assert.AreEqual(labels.IndexOf("TrueHD") + 1, labels.IndexOf("TrueHD Atmos"));
        Assert.AreEqual(labels.IndexOf("E-AC-3") + 1, labels.IndexOf("E-AC-3 Atmos"));
        Assert.AreEqual(labels.IndexOf("DTS-HD Master Audio") + 1, labels.IndexOf("DTS:X"));
        Assert.IsFalse(labels.Contains("Unknown"));
    }

    // --- Template placeholders ---

    [TestMethod]
    public void Template_YannsAudioNames()
    {
        var names = new Dictionary<string, string>
        {
            ["TrueHD"] = "Dolby TrueHD",
            ["E-AC-3"] = "Dolby EAC3",
            ["AC-3"] = "Dolby AC-3"
        };
        const string template = "{language} - {codec} {channels}";

        var truehd = Atmos(nameof(AudioCodec.TrueHd), channels: 8);
        var ac3 = Audio(codec: nameof(AudioCodec.Ac3), channels: 6);

        Assert.AreEqual("English - Dolby TrueHD Atmos 7.1", truehd.ApplyTrackNameTemplate(template, names));
        Assert.AreEqual("English - Dolby AC-3 5.1", ac3.ApplyTrackNameTemplate(template, names));
    }

    [TestMethod]
    public void Template_EmptyTokenLeavesNoDash()
    {
        var names = new Dictionary<string, string> { ["E-AC-3"] = "Dolby E-AC-3" };
        var eac3 = Audio(codec: nameof(AudioCodec.Eac3), channels: 6);

        Assert.AreEqual("English - Dolby E-AC-3 5.1", eac3.ApplyTrackNameTemplate("{language} - {codec} {channels} - {dub}", names));
        Assert.AreEqual("English - Dolby E-AC-3 5.1", eac3.ApplyTrackNameTemplate("{language} - {forced} - {codec} {channels}", names));
        Assert.AreEqual("Dolby E-AC-3 5.1", eac3.ApplyTrackNameTemplate("{forced} - {codec} {channels}", names));
        Assert.AreEqual("English - Dolby E-AC-3 5.1", eac3.ApplyTrackNameTemplate("{language} - {codec} {channels} ({commentary})", names));
        Assert.AreEqual("English | Dolby E-AC-3", eac3.ApplyTrackNameTemplate("{language} | {dub} | {codec}", names));
    }

    [TestMethod]
    public void TidySeparators_KeepsDashesInsideWords()
    {
        Assert.AreEqual("English - DTS-HD MA 5.1", MediaFileExtensions.TidySeparators("English - DTS-HD MA 5.1 -"));
        Assert.AreEqual("English - E-AC-3 - Dub", MediaFileExtensions.TidySeparators("English - E-AC-3 - Dub"));
        Assert.AreEqual("English (Forced) - PGS", MediaFileExtensions.TidySeparators("English (Forced) -  - PGS"));
        Assert.AreEqual("", MediaFileExtensions.TidySeparators(" - "));
    }

    [TestMethod]
    public void Template_ObjectPlaceholder()
    {
        var track = Atmos(nameof(AudioCodec.Eac3), channels: 6);

        Assert.AreEqual("English Atmos", track.ApplyTrackNameTemplate("{language} {object}"));
        Assert.AreEqual("English", Audio().ApplyTrackNameTemplate("{language} {object}"));
    }

    [TestMethod]
    public void Template_WithoutCodecNames_MatchesUpstream()
    {
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 6);

        Assert.AreEqual("English AC-3 5.1", track.ApplyTrackNameTemplate("{language} {codec} {channels}"));
    }

    // --- {description} ---

    [TestMethod]
    [DataRow(null, "")]
    [DataRow("Commentary by John Carpenter", "Commentary by John Carpenter")]
    [DataRow("English - Dolby AC-3 2.0 (Commentary by John Carpenter)", "Commentary by John Carpenter")]
    [DataRow("(Commentary)", "Commentary")]
    [DataRow("[Commentary]", "Commentary")]
    [DataRow("Commentary (Director)", "Commentary (Director)")]
    public void TrackDescription_StripsOwnPrefix(string? name, string expected)
    {
        Assert.AreEqual(expected, MediaFileExtensions.TrackDescription(name));
    }

    [TestMethod]
    public void Template_DescriptionDoesNotNestOnRerun()
    {
        var names = new Dictionary<string, string> { ["AC-3"] = "Dolby AC-3" };
        const string template = "{language} - {codec} {channels} ({description})";
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true,
            trackName: "Commentary by John Carpenter");

        var first = track.ApplyTrackNameTemplate(template, names);
        track.Name = first;
        var second = track.ApplyTrackNameTemplate(template, names);

        Assert.AreEqual("English - Dolby AC-3 2.0 (Commentary by John Carpenter)", first);
        Assert.AreEqual(first, second);
    }

    private const string CommentaryTemplate = "{language} - {codec} {channels} ({description})";
    private const string AudioTemplate = "{language} - {codec} {channels} {dub}";

    [TestMethod]
    public void Template_AnyDescriptionDoesNotNestOnRerun()
    {
        // Only "comment" brackets were recognised before: "Isolated score" nested on every run.
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "Isolated score");

        var first = track.ApplyTrackNameTemplate(CommentaryTemplate);
        track.Name = first;
        var second = track.ApplyTrackNameTemplate(CommentaryTemplate);

        Assert.AreEqual("English - AC-3 2.0 (Isolated score)", first);
        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public void Template_NameFromAnotherTemplateIsNotItsOwnDescription()
    {
        // Named by the default template, then flagged as a commentary: the old name is not the description.
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "English - AC-3 2.0");

        Assert.AreEqual("English - AC-3 2.0 (Commentary)",
            track.ApplyTrackNameTemplate(CommentaryTemplate, namedBy: [AudioTemplate]));
    }

    [TestMethod]
    public void Template_EmptyCommentaryIsDescribedAsOne()
    {
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true);

        Assert.AreEqual("English - AC-3 2.0 (Commentary)", track.ApplyTrackNameTemplate(CommentaryTemplate));
        Assert.AreEqual("English (Commentary) - AC-3",
            track.ApplyTrackNameTemplate("{language} (Commentary) - {description} - {codec}"), "the template says it already");
        Assert.AreEqual("English - AC-3 2.0 - Commentary",
            track.ApplyTrackNameTemplate("{language} - {codec} {channels} - {commentary} {description}"));
        Assert.AreEqual("English - AC-3 2.0", Audio(codec: nameof(AudioCodec.Ac3), channels: 2)
            .ApplyTrackNameTemplate(CommentaryTemplate), "not a commentary");
    }

    [TestMethod]
    public void Template_TypedDescriptionFillsTheToken()
    {
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "English - AC-3 2.0 (Commentary)");

        Assert.AreEqual("English - AC-3 2.0 (Commentary by John Carpenter)",
            track.ApplyTrackNameTemplate(CommentaryTemplate, description: "Commentary by John Carpenter"));
    }

    [TestMethod]
    public void Template_WithoutTheTokenKeepsATypedDescriptionInBrackets()
    {
        var track = Audio(codec: nameof(AudioCodec.Ac3), channels: 2);

        var named = track.ApplyTrackNameTemplate(AudioTemplate, description: "Remastered mix");
        track.Name = named;

        Assert.AreEqual("English - AC-3 2.0 (Remastered mix)", named);
        Assert.AreEqual(named, track.ApplyTrackNameTemplate(AudioTemplate), "kept on a rerun");
        Assert.AreEqual("English - AC-3 2.0", Audio(codec: nameof(AudioCodec.Ac3), channels: 2, trackName: "Surround")
            .ApplyTrackNameTemplate(AudioTemplate), "a name no template wrote is not kept");
    }

    [TestMethod]
    public void TrackDescription_IsTheTextTheTemplateDidNotWrite()
    {
        var track = Sub(commentary: true, codec: nameof(SubtitleCodec.Pgs),
            trackName: "English (Commentary) - Director and cast - PGS");

        Assert.AreEqual("Director and cast", track.TrackDescription(["{language} (Commentary) - {description} - {codec}"]));
        Assert.AreEqual("Some release tag", Sub(trackName: "Some release tag").TrackDescription(["{language} - {codec}"]));
    }

    private const string SubTemplate = "{language} {dub} - {codec}";
    private const string SubCommentaryTemplate = "{language} (Commentary) - {description} - {codec}";

    [TestMethod]
    [DataRow("English (Commentary)")]
    [DataRow("Commentary")]
    [DataRow("English Commentary")]
    [DataRow("ENG - Commentary")]
    [DataRow("[English] Commentaries")]
    [DataRow("English (Commentary Subtitles)")]
    public void Template_ANameThatOnlySaysCommentaryIsNotADescription(string name)
    {
        // Release groups name commentary subtitles "English (Commentary)": it said it twice.
        var track = Sub(codec: nameof(SubtitleCodec.Pgs), commentary: true, trackName: name);

        var first = track.ApplyTrackNameTemplate(SubCommentaryTemplate);
        track.Name = first;

        Assert.AreEqual("English (Commentary) - PGS", first);
        Assert.AreEqual(first, track.ApplyTrackNameTemplate(SubCommentaryTemplate), "stable on a rerun");
    }

    [TestMethod]
    public void Template_TrackNameAndOriginalNameDropTheRepeatToo()
    {
        var track = Sub(language: "French", codec: nameof(SubtitleCodec.Pgs), commentary: true, trackName: "French (Commentary)");
        track.OriginalName = "Français (Commentaire)";

        Assert.AreEqual("French (Commentary) - PGS",
            track.ApplyTrackNameTemplate("{language} (Commentary) - {trackname} - {codec}"));
        Assert.AreEqual("French (Commentary) - PGS",
            track.ApplyTrackNameTemplate("{language} (Commentary) - {originalname} - {codec}"));
    }

    [TestMethod]
    [DataRow("English (SDH)", "{language} (SDH) - {description} - {codec}", "English (SDH) - PGS")]
    [DataRow("English CC", "{language} (SDH) - {trackname} - {codec}", "English (SDH) - PGS")]
    [DataRow("English (Forced)", "{language} (Forced) - {trackname} - {codec}", "English (Forced) - PGS")]
    [DataRow("Foreign Parts Only", "{language} (Forced) - {trackname} - {codec}", "English (Forced) - Foreign Parts Only - PGS")]
    public void Template_SdhAndForcedNamesThatOnlyRepeatAreDropped(string name, string template, string expected)
    {
        var track = Sub(codec: nameof(SubtitleCodec.Pgs), hi: name.Contains("SDH") || name.Contains("CC"),
            forced: template.Contains("Forced"), trackName: name);

        Assert.AreEqual(expected, track.ApplyTrackNameTemplate(template));
    }

    [TestMethod]
    public void Template_ARealDescriptionIsKept()
    {
        var sub = Sub(codec: nameof(SubtitleCodec.Pgs), commentary: true,
            trackName: "Commentary with Director Chris Wedge");
        Assert.AreEqual("English (Commentary) - Commentary with Director Chris Wedge - PGS",
            sub.ApplyTrackNameTemplate(SubCommentaryTemplate));

        var audio = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "English (Commentary)");
        Assert.AreEqual("English - AC-3 2.0 (Commentary)", audio.ApplyTrackNameTemplate(CommentaryTemplate),
            "the audio template does not say Commentary, so the word stays");

        Assert.AreEqual("English", Sub(trackName: "English").ApplyTrackNameTemplate("{trackname}"),
            "nothing else in the name: the name is all there is");
    }

    [TestMethod]
    [DataRow("English", "English (Commentary #1)", "English (Commentary #1) - PGS")]
    [DataRow("English", "English (Commentary #2)", "English (Commentary #2) - PGS")]
    [DataRow("English", "Commentary 2", "English (Commentary #2) - PGS")]
    [DataRow("French", "French (Commentary #2)", "French (Commentary #2) - PGS")]
    [DataRow("French", "Français (Commentaire #1)", "French (Commentary #1) - PGS")]
    [DataRow("French (Canada)", "French (Canadian) (Commentary #1)", "French (Canada) (Commentary #1) - PGS")]
    [DataRow("French (France)", "French (Parisian) (Commentary #1)", "French (France) (Commentary #1) - PGS")]
    [DataRow("French (Canada)", "French (Canada) (Commentary) - French (Canadian) (Commentary #2) - PGS",
        "French (Canada) (Commentary #2) - PGS", DisplayName = "A name nested by an earlier run comes apart")]
    public void Template_ANumberedCommentaryKeepsItsNumberOnce(string language, string name, string expected)
    {
        // Release groups number commentaries: "English (Commentary #1)", "(Commentary #2)".
        foreach (var template in new[]
                 {
                     SubCommentaryTemplate, "{language} (Commentary) - {trackname} - {codec}",
                     "{language} (Commentary) - {originalname} - {codec}",
                 })
        {
            var track = Sub(language: language, codec: nameof(SubtitleCodec.Pgs), commentary: true, trackName: name);
            track.OriginalName = name;

            var first = track.ApplyTrackNameTemplate(template);
            track.Name = first;

            Assert.AreEqual(expected, first, template);
            Assert.AreEqual(first, track.ApplyTrackNameTemplate(template), $"stable on a rerun: {template}");
        }
    }

    [TestMethod]
    public void Template_ANumberedAudioCommentaryStaysInBrackets()
    {
        // The audio template does not say Commentary, so there is nothing to number.
        var audio = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "Commentary #2");
        Assert.AreEqual("English - AC-3 2.0 (Commentary #2)", audio.ApplyTrackNameTemplate(CommentaryTemplate));

        // A number in the codec part does not swallow the commentary's own.
        var says = Audio(codec: nameof(AudioCodec.Ac3), channels: 2, commentary: true, trackName: "English (Commentary #2)");
        Assert.AreEqual("English (Commentary #2) - AC-3 2.0",
            says.ApplyTrackNameTemplate("{language} (Commentary) - {codec} {channels} - {description}"));
    }

    [TestMethod]
    [DataRow("English (Director's Notes)", "English - PGS (Director's Notes)")]
    [DataRow("English [Director's notes]", "English - PGS (Director's notes)")]
    [DataRow("Eng (Director's Notes)", "English - PGS (Director's Notes)")]
    [DataRow("English", "English - PGS")]
    [DataRow("English (Subtitles)", "English - PGS")]
    // Special-track words go after the language, the way the flag overrides write "(SDH)".
    [DataRow("English (Trivia)", "English (Trivia) - PGS")]
    [DataRow("English [Trivia track]", "English (Trivia) - PGS")]
    [DataRow("Trivia", "English (Trivia) - PGS")]
    [DataRow("Isolated Score", "English (Isolated Score) - PGS")]
    [DataRow("Some release (2019)", "English - PGS")]
    public void Template_ALanguageNoteIsKept(string name, string expected)
    {
        // "English (Trivia)" with no flag: the plain template dropped "Trivia".
        var track = Sub(codec: nameof(SubtitleCodec.Pgs), trackName: name);

        var first = track.ApplyTrackNameTemplate(SubTemplate);
        track.Name = first;

        Assert.AreEqual(expected, first);
        Assert.AreEqual(first, track.ApplyTrackNameTemplate(SubTemplate), "stable on a rerun");
    }

    [TestMethod]
    public void Template_ALanguageNoteTheOverrideSaysIsNotRepeated()
    {
        var sdh = Sub(codec: nameof(SubtitleCodec.Pgs), hi: true, trackName: "English (SDH)");
        Assert.AreEqual("English (SDH) - PGS", sdh.ApplyTrackNameTemplate("{language} (SDH) - {codec}"));

        var second = Sub(codec: nameof(SubtitleCodec.Pgs), hi: true, trackName: "English (SDH #2)");
        Assert.AreEqual("English (SDH #2) - PGS", second.ApplyTrackNameTemplate("{language} (SDH) - {codec}"));
    }

    [TestMethod]
    public void RedundantName_FindsANumberOnAFlagWord()
    {
        var check = RedundantName.Check("English (Commentary #2)", "English (Commentary) - PGS", "English");
        Assert.IsFalse(check.Redundant);
        Assert.AreEqual("2", check.Number);
        Assert.AreEqual("Commentary", check.After);
        Assert.AreEqual("English (Commentary #2) - PGS", RedundantName.WriteNumber("English (Commentary) - PGS", "Commentary", "2"));
        Assert.AreEqual("English (Commentary #2) - PGS", RedundantName.WriteNumber("English (Commentary #2) - PGS", "Commentary", "3"),
            "a number already there stays");

        Assert.IsNull(RedundantName.Check("English 2", "English - AC-3 2.0", "English").Number, "no flag word, no number");
        Assert.AreEqual("Trivia", RedundantName.LanguageNote("English (Trivia)", "English"));
        Assert.IsNull(RedundantName.LanguageNote("Director (Trivia)", "English"));
    }

    [TestMethod]
    public void RedundantName_CountsTheLanguagesOtherNames()
    {
        Assert.IsTrue(RedundantName.AddsNothing("FRE (Commentaire)", "French (Commentary) - PGS", "French"));
        Assert.IsTrue(RedundantName.AddsNothing("Français", "French - PGS", "French"));
        Assert.IsTrue(RedundantName.AddsNothing("French (Canadian)", "French (Canada) - PGS", "French (Canada)"),
            "a variant's own words say the variant");
        Assert.IsTrue(RedundantName.AddsNothing("Parisian", "French (France) - PGS", "French (France)"));
        Assert.IsFalse(RedundantName.AddsNothing("French (Canadian)", "French - PGS", "French"),
            "on a plain French track, Canadian says something");
        Assert.IsFalse(RedundantName.AddsNothing("English", "French - PGS", "French"), "another language says something");
        Assert.IsFalse(RedundantName.AddsNothing("Director and cast", "English (Commentary) - PGS", "English"));
        Assert.IsFalse(RedundantName.AddsNothing("", "English - PGS", "English"));
    }

    // --- Quality scoring ---

    [TestMethod]
    public void QualityScore_DetectedAtmos_CountsWithoutTheWordInTheName()
    {
        var atmos = Atmos(nameof(AudioCodec.TrueHd), channels: 8);
        atmos.Name = "English - Dolby TrueHD 7.1";
        var plain = Audio(codec: nameof(AudioCodec.TrueHd), channels: 8);

        Assert.IsTrue(TrackQualityScorer.ScoreAudio(atmos) > TrackQualityScorer.ScoreAudio(plain));
    }

    private static TrackSnapshot Atmos(string codec, int channels = 8)
    {
        var track = Audio(codec: codec, channels: channels);
        track.AudioFeature = AudioFeature.Atmos;
        return track;
    }
}

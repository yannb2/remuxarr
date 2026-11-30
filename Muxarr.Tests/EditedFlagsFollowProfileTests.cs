using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using Muxarr.Web.Components.Shared.Modals;
using Muxarr.Web.Services;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

// Yann 2026-11-29: SDH ticked on a subtitle in the Tracks table, then a remux: the track kept its
// old place ("Order within a language" read the old flags) and only moved on a second remux. The
// table now keeps the profile's order and default flags as flags, languages and ticks change.
[TestClass]
public class EditedFlagsFollowProfileTests
{
    private const string Pgs = nameof(SubtitleCodec.Pgs);
    private const string Srt = nameof(SubtitleCodec.Srt);

    private static Profile WithinLanguage(DefaultTrackStrategy subtitleDefaults = DefaultTrackStrategy.DontChange,
        bool addSrt = false) => MakeProfile(subtitle: new TrackSettings
    {
        Enabled = true,
        ReorderStrategy = TrackReorderStrategy.MatchLanguagePriority,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")), new LanguagePreference(IsoLanguage.Find("French"))],
        OrderWithinLanguage = true,
        DefaultStrategy = subtitleDefaults,
        AddSrtWithoutSdh = addSrt
    });

    private static MediaFile Disc(Profile profile)
    {
        // The SDH track comes first on the disc and nothing flags it.
        var file = MakeFile("English", Video(0), Audio(1, "English", isDefault: true),
            Sub(2, "English", Pgs),
            Sub(3, "English", Pgs),
            Sub(4, "French", Pgs));
        file.Snapshot.ContainerType = "Matroska";
        file.Profile = profile;
        return file;
    }

    private static int[] Subtitles(CustomConversionEditor editor) =>
        editor.Build().Tracks.Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToArray();

    private static TrackSnapshot Track(CustomConversionEditor editor, int index) =>
        editor.Tracks.Single(t => t.Index == index);

    [TestMethod]
    public void SdhTicked_MovesTheTrackInTheSameRemux()
    {
        var profile = WithinLanguage();
        var file = Disc(profile);
        var editor = new CustomConversionEditor(file);
        editor.ApplyProfile(profile);
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, Subtitles(editor), "two plain English tracks: the file's order");

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor), "Full before SDH within English");
        Assert.IsTrue(editor.IsEdited);

        // What the second remux used to do: the profile on the file with the flag set.
        var secondRun = SdhFreeSrt.WithPlanFlags(file, editor.Build()).BuildTargetFromProfile(profile);
        CollectionAssert.AreEqual(secondRun.Tracks.Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToArray(),
            Subtitles(editor), "nothing left for a second remux to move");
    }

    [TestMethod]
    public void SdhUnticked_PutsTheTrackBack()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = false);

        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, Subtitles(editor));
        Assert.IsFalse(editor.IsEdited, "back to how the table was filled");
    }

    [TestMethod]
    public void TrackChecksFlagButton_MovesTheTrackToo()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.ApplyPresets(new Dictionary<int, TrackFlagPreset> { [2] = new(HearingImpaired: true) });

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor));
    }

    [TestMethod]
    public void ForcedTicked_GoesFirstInItsLanguage()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.Edit(Track(editor, 3), t => t.IsForced = true);

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor));
    }

    [TestMethod]
    public void LanguageChanged_MovesTheTrackToItsLanguage()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.SetLanguage(Track(editor, 2), "French");

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor), "English before French; French in file order");
    }

    [TestMethod]
    public void MovedByHand_TheOrderIsTheUsers()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.Move(Track(editor, 4), -1);
        Assert.IsFalse(editor.OrderFollowsProfile);
        Assert.IsTrue(editor.OrderSetByHand, "the panel says so");
        CollectionAssert.AreEqual(new[] { 2, 4, 3 }, Subtitles(editor));

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);
        CollectionAssert.AreEqual(new[] { 2, 4, 3 }, Subtitles(editor), "a flag no longer moves anything");

        editor.ApplyProfile(profile);
        Assert.IsTrue(editor.OrderFollowsProfile, "Apply Profile hands the order back");
    }

    [TestMethod]
    public void NoProfileApplied_FlagsMoveNothing()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, Subtitles(editor), "the table shows the file as it is");
    }

    [TestMethod]
    public void UntickedTrack_StaysOnItsRow_TickedBackJoinsTheOrder()
    {
        var profile = WithinLanguage();
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.ToggleTrack(Track(editor, 3));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, editor.Tracks.Select(t => t.Index).ToArray(), "no row jumps");

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);
        editor.ToggleTrack(Track(editor, 3));

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor), "the Full track ticked back goes before the SDH one");
    }

    [TestMethod]
    public void Defaults_FollowTheEditedFlags()
    {
        // Spec compliant: every subtitle default except SDH, forced, commentary...
        var profile = WithinLanguage(DefaultTrackStrategy.SpecCompliant);
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);
        Assert.IsTrue(Track(editor, 2).IsDefault);

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        Assert.IsFalse(Track(editor, 2).IsDefault, "an SDH track is not a default track");
        Assert.AreEqual(false, editor.Build().Tracks.Single(t => t.Index == 2).IsDefault);
    }

    [TestMethod]
    public void Defaults_SetByHandStayAsSet()
    {
        var profile = WithinLanguage(DefaultTrackStrategy.SpecCompliant);
        var editor = new CustomConversionEditor(Disc(profile));
        editor.ApplyProfile(profile);

        editor.Edit(Track(editor, 3), t => t.IsDefault = false);
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        Assert.IsFalse(Track(editor, 3).IsDefault, "the user's choice");
        Assert.IsTrue(Track(editor, 2).IsDefault, "subtitle defaults are the user's now");
        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor), "the order still follows");
    }

    [TestMethod]
    public void ForeignAudio_SdhTicked_DefaultGoesToTheFullTrack()
    {
        // Forced, or a full subtitle for foreign audio: a French film, English first.
        var profile = WithinLanguage(DefaultTrackStrategy.ForcedOrForeignAudio);
        var file = MakeFile("French", Video(0), Audio(1, "French", isDefault: true),
            Sub(2, "English", Pgs),
            Sub(3, "English", Pgs));
        file.Snapshot.ContainerType = "Matroska";
        file.Profile = profile;
        var editor = new CustomConversionEditor(file);
        editor.ApplyProfile(profile);
        Assert.IsTrue(Track(editor, 2).IsDefault, "the first full English track");

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        Assert.IsFalse(Track(editor, 2).IsDefault);
        Assert.IsTrue(Track(editor, 3).IsDefault, "the full track takes the default");
    }

    [TestMethod]
    public void SdhFreeSrt_PlacedAmongTheEditedFlags()
    {
        // Text before pictures. English: SDH ticked on track 2, Forced on track 3, so the SRT
        // without SDH is the only full English track: Forced 3, then the SRT, then SDH 2. Read
        // with the SDH flag alone, 3 was a full picture track and the SRT went in front of it.
        var profile = WithinLanguage(addSrt: true);
        profile.SubtitleSettings.TextBeforePictures = true;
        var file = MakeFile("English", Video(0), Audio(1, "English", isDefault: true),
            Sub(2, "English", Pgs),
            Sub(3, "English", Pgs),
            Sub(4, "French", Srt));
        file.Snapshot.ContainerType = "Matroska";
        file.Profile = profile;
        var editor = new CustomConversionEditor(file);
        editor.ApplyProfile(profile);

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);
        editor.Edit(Track(editor, 3), t => t.IsForced = true);
        var plan = editor.Build();

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Subtitles(editor));
        var srt = SdhFreeSrt.Find(file, plan, profile).Single();
        Assert.AreEqual(2, srt.SourceIndex);
        Assert.AreEqual(2, srt.BeforeIndex, "after the Forced track, before the SDH one");
    }

    [TestMethod]
    public void OrderTracks_IsTheProfilesOrder()
    {
        var settings = WithinLanguage().SubtitleSettings;
        var tracks = new List<TrackSnapshot>
        {
            Sub(4, "French", Pgs), Sub(2, "English", Pgs, hi: true), Sub(3, "English", Pgs)
        };

        var ordered = tracks.OrderTracks(settings, "English");

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, ordered.Select(t => t.Index).ToArray());
        CollectionAssert.AreEqual(ordered.Select(t => t.Index).ToArray(),
            tracks.GetAllowedTracks(settings, "English").Select(t => t.Index).ToArray());
    }
}

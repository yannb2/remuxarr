using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using Muxarr.Web.Components.Shared.Modals;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

// Yann 2026-12-01: the Tracks table on the file page must not reorder its rows, or checking the
// file in VLC means hunting for each track; show the current track # and the new track # instead.
// Rows stay in the file's order (FileOrder), the new order lives in Tracks and shows as NewNumber.
// This also covers 2026-11-30 (screen recording): a flag clicked on one row must not slide that
// track away under the pointer, so the next click lands on the track meant.
[TestClass]
public class FileOrderRowsTests
{
    private const string Pgs = nameof(SubtitleCodec.Pgs);

    private static Profile WithinLanguage() => MakeProfile(subtitle: new TrackSettings
    {
        Enabled = true,
        ReorderStrategy = TrackReorderStrategy.MatchLanguagePriority,
        AllowedLanguages = [new LanguagePreference(IsoLanguage.Find("English")), new LanguagePreference(IsoLanguage.Find("French"))],
        OrderWithinLanguage = true
    });

    private static CustomConversionEditor Editor()
    {
        var profile = WithinLanguage();
        var file = MakeFile("English", Video(0), Audio(1, "English", isDefault: true),
            Sub(2, "English", Pgs),
            Sub(3, "English", Pgs),
            Sub(4, "French", Pgs));
        file.Snapshot.ContainerType = "Matroska";
        file.Profile = profile;
        var editor = new CustomConversionEditor(file);
        editor.ApplyProfile(profile);
        return editor;
    }

    private static int[] Rows(CustomConversionEditor editor) =>
        editor.FileOrder.Select(t => t.Index).ToArray();

    private static int[] Queued(CustomConversionEditor editor) =>
        editor.Build().Tracks.Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToArray();

    private static TrackSnapshot Track(CustomConversionEditor editor, int index) =>
        editor.FileOrder.Single(t => t.Index == index);

    [TestMethod]
    public void FlaggedTrack_RowStays_NewNumberFollowsTheProfile()
    {
        var editor = Editor();

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, Rows(editor), "rows keep the file's order");
        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Queued(editor), "what goes out is the profile's order");
        Assert.AreEqual(3, editor.NewNumber(Track(editor, 2)), "the SDH track becomes #3");
        Assert.AreEqual(2, editor.NewNumber(Track(editor, 3)), "the full track becomes #2");
        Assert.IsTrue(editor.Renumbered(Track(editor, 2)));
        Assert.IsFalse(editor.Renumbered(Track(editor, 4)));
    }

    [TestMethod]
    public void TheRecording_SecondClickLandsOnTheTrackMeant()
    {
        var editor = Editor();

        // SDH on the first subtitle row, then Commentary on the second row: each on the track it was meant for.
        var rows = editor.FileOrder.Where(t => t.Type == MediaTrackType.Subtitles).ToList();
        editor.Edit(rows[0], t => t.IsHearingImpaired = true);
        rows = editor.FileOrder.Where(t => t.Type == MediaTrackType.Subtitles).ToList();
        editor.Edit(rows[1], t => t.IsCommentary = true);

        Assert.IsTrue(Track(editor, 2).IsHearingImpaired);
        Assert.IsFalse(Track(editor, 2).IsCommentary);
        Assert.IsTrue(Track(editor, 3).IsCommentary);
        Assert.IsFalse(Track(editor, 3).IsHearingImpaired);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, Rows(editor));
    }

    [TestMethod]
    public void Move_ChangesTheNewNumbersOnly()
    {
        var editor = Editor();

        editor.Move(Track(editor, 4), -1);

        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, Rows(editor));
        CollectionAssert.AreEqual(new[] { 2, 4, 3 }, Queued(editor));
        Assert.AreEqual(3, editor.NewNumber(Track(editor, 4)));
        Assert.AreEqual(4, editor.NewNumber(Track(editor, 3)));
        Assert.IsTrue(editor.OrderSetByHand);
    }

    [TestMethod]
    public void DroppedTrack_HasNoNewNumber_AndMovesSkipIt()
    {
        var editor = Editor();
        editor.ToggleTrack(Track(editor, 3));

        Assert.IsNull(editor.NewNumber(Track(editor, 3)));
        Assert.AreEqual(3, editor.NewNumber(Track(editor, 4)), "French moves up into the gap");
        Assert.IsFalse(editor.CanMoveUp(Track(editor, 3)), "a dropped track has no place to move");
        Assert.IsFalse(editor.CanMoveDown(Track(editor, 3)));
        Assert.IsFalse(editor.CanMoveDown(Track(editor, 4)), "French is the last kept subtitle");

        editor.Move(Track(editor, 4), -1);

        CollectionAssert.AreEqual(new[] { 4, 2 }, Queued(editor), "one click swaps French with the kept English");
    }

    [TestMethod]
    public void FileOrder_GroupsTypesAsTheFileListsThem()
    {
        var file = MakeFile("English", Video(0), Audio(1, "English"), Sub(2, "English", Pgs), Audio(3, "French"));
        var editor = new CustomConversionEditor(file);

        CollectionAssert.AreEqual(new[] { 0, 1, 3, 2 }, Rows(editor), "a stray audio track joins the audio rows");
        Assert.IsFalse(editor.FileOrder.Any(editor.Renumbered), "nothing moved, so every track keeps its number");
    }
}

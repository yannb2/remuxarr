using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using Muxarr.Web.Components.Shared.Modals;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

// Yann 2026-11-30 (screen recording): SDH clicked on the first English subtitle, the track slid
// under the commentary track at once, so the next click (meant for the commentary track) hit the
// SDH track instead, and the two swapped places on every click. While the pointer is on the table
// the rows now hold still; the profile's order catches up when it leaves, and Build queues that
// order all along.
[TestClass]
public class RowsHoldStillTests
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

    private static int[] OnScreen(CustomConversionEditor editor) =>
        editor.Tracks.Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToArray();

    private static int[] Queued(CustomConversionEditor editor) =>
        editor.Build().Tracks.Where(t => t.Type == MediaTrackType.Subtitles).Select(t => t.Index).ToArray();

    private static TrackSnapshot Track(CustomConversionEditor editor, int index) =>
        editor.Tracks.Single(t => t.Index == index);

    [TestMethod]
    public void PointerOnTable_FlaggedTrackStaysOnItsRow_QueuedInTheProfilesOrder()
    {
        var editor = Editor();
        editor.HoldOrder();

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, OnScreen(editor), "the row stays under the pointer");
        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, Queued(editor), "what goes out is the profile's order");
        Assert.IsTrue(editor.OrderOwed(MediaTrackType.Subtitles));
        Assert.IsFalse(editor.OrderOwed(MediaTrackType.Audio));
    }

    [TestMethod]
    public void PointerLeaves_TheRowsMove()
    {
        var editor = Editor();
        editor.HoldOrder();
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        editor.ReleaseOrder();

        CollectionAssert.AreEqual(new[] { 3, 2, 4 }, OnScreen(editor));
        Assert.IsFalse(editor.OrderOwed(MediaTrackType.Subtitles));

        // With the pointer off the table an edit moves the row at once, as before.
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = false);
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, OnScreen(editor));
    }

    [TestMethod]
    public void TheRecording_SecondClickLandsOnTheTrackMeant()
    {
        var editor = Editor();
        editor.HoldOrder();

        // SDH on the first row, then Commentary on the second row: each on the track it was meant for.
        editor.Edit(editor.Tracks.First(t => t.Type == MediaTrackType.Subtitles), t => t.IsHearingImpaired = true);
        editor.Edit(editor.Tracks.Where(t => t.Type == MediaTrackType.Subtitles).ElementAt(1), t => t.IsCommentary = true);

        Assert.IsTrue(Track(editor, 2).IsHearingImpaired);
        Assert.IsFalse(Track(editor, 2).IsCommentary);
        Assert.IsTrue(Track(editor, 3).IsCommentary);
        Assert.IsFalse(Track(editor, 3).IsHearingImpaired);
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, OnScreen(editor));
    }

    [TestMethod]
    public void FlagUndoneBeforeLeaving_NothingOwed()
    {
        var editor = Editor();
        editor.HoldOrder();

        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = false);

        Assert.IsFalse(editor.OrderOwed(MediaTrackType.Subtitles));
        Assert.IsFalse(editor.IsEdited);
    }

    [TestMethod]
    public void MovedByHandWhileOwed_TheOrderOnScreenIsTheUsers()
    {
        var editor = Editor();
        editor.HoldOrder();
        editor.Edit(Track(editor, 2), t => t.IsHearingImpaired = true);

        editor.Move(Track(editor, 4), -1);
        editor.ReleaseOrder();

        CollectionAssert.AreEqual(new[] { 2, 4, 3 }, OnScreen(editor));
        CollectionAssert.AreEqual(new[] { 2, 4, 3 }, Queued(editor));
        Assert.IsTrue(editor.OrderSetByHand);
    }
}

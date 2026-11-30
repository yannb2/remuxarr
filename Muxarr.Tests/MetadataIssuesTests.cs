using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>Why a file counts under Metadata issues: each change the profile would still make, with its reason.</summary>
[TestClass]
public class MetadataIssuesTests
{
    [TestMethod]
    public void VideoLanguage_NamesTheTrackAndTheSetting()
    {
        var file = MakeFile("French", Video(0));
        var profile = MakeProfile();
        profile.VideoSettings.VideoLanguage = VideoLanguageMode.OriginalLanguage;

        var issue = file.MetadataIssues(profile).Single();

        Assert.AreEqual(0, issue.TrackIndex);
        Assert.AreEqual(MediaTrackType.Video, issue.Type);
        StringAssert.Contains(issue.Detail, "language code \"und\" ->");
        StringAssert.Contains(issue.Detail, "video language setting");
        Assert.IsTrue(file.CheckHasNonStandardMetadata(profile));
    }

    [TestMethod]
    public void AFlagChange_SaysOnOffAndWhy()
    {
        var file = MakeFile("English", Video(0), Audio(1, "English"));
        var profile = MakeProfile();
        var target = file.BuildTargetFromProfile(profile);
        var audio = target.Tracks.Single(t => t.Index == 1);
        Assert.IsFalse(file.MetadataIssues(profile, target).Any(i => i.Detail.StartsWith("Original")));
        audio.IsOriginal = true;

        var issue = file.MetadataIssues(profile, target).Single(i => i.Detail.StartsWith("Original"));

        Assert.AreEqual(1, issue.TrackIndex);
        StringAssert.StartsWith(issue.Detail, "Original flag off -> on");
        StringAssert.Contains(issue.Detail, "original language (English)");
        Assert.IsTrue(file.CheckHasNonStandardMetadata(profile, target));
    }

    [TestMethod]
    public void TemplateName_SaysOldAndNew()
    {
        var file = MakeFile("English", Video(0), Audio(1, "English", trackName: "Surround 5.1", isOriginal: true));
        var profile = MakeProfile(new TrackSettings
        {
            Enabled = true,
            StandardizeTrackNames = true,
            TrackNameTemplate = "{language} {channels}",
            AllowedLanguages = [IsoLanguage.Find("English")]
        });

        var issue = file.MetadataIssues(profile).Single(i => i.Detail.StartsWith("name"));

        StringAssert.Contains(issue.Detail, "\"Surround 5.1\" ->");
        StringAssert.Contains(issue.Detail, "name template");
        StringAssert.StartsWith(issue.What, "Track 1 (English");
    }

    [TestMethod]
    public void NothingToChange_NoIssues()
    {
        var file = MakeFile(null, Video(0));

        Assert.AreEqual(0, file.MetadataIssues(MakeProfile()).Count);
        Assert.AreEqual(0, file.MetadataIssues(null).Count);
        Assert.IsFalse(file.CheckHasNonStandardMetadata(MakeProfile()));
    }

    [TestMethod]
    public void ClearedTitle_SaysTheProfileSetting()
    {
        var file = MakeFile(null, Video(0));
        file.Snapshot.Title = "Some.Release.Name";

        var issue = file.MetadataIssues(MakeProfile(clearFileTitle: true)).Single();

        Assert.IsNull(issue.TrackIndex);
        Assert.AreEqual("File title", issue.What);
        StringAssert.Contains(issue.Detail, "Clear the file title");
    }
}

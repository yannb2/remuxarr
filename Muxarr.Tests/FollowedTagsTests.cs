using Muxarr.Core.Extensions;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;
using Muxarr.Web.Components.Shared.Modals;
using Muxarr.Web.Services;

namespace Muxarr.Tests;

/// <summary>
/// DV_PROFILE, HDR_FORMAT, VIDEO_CODEC and the title's edition follow the file on every conversion,
/// spelled as tag_release.py and Ripparr write them; hand edits win.
/// </summary>
[TestClass]
public class FollowedTagsTests
{
    private const string MoviePath = "/movies/live-action/The Matrix (1999)/The Matrix (1999) [BDRemux].mkv";
    private const string EpisodePath = "/tv/live-action/Show (2020)/Season 01/Show (2020) - S01E02 - Pilot.mkv";

    private static List<FileTag> Tags(params (string Name, string Value)[] tags)
    {
        return tags.Select(t => new FileTag { Name = t.Name, Value = t.Value }).ToList();
    }

    private static TrackSnapshot DvVideo(string? dvProfile = "7", string? layer = "FEL", string? hdr = HdrInfo.Hdr10)
    {
        var video = TestData.Video(0);
        video.DvProfile = dvProfile;
        video.DvLayer = layer;
        video.HdrFormat = hdr;
        return video;
    }

    private static MediaFile Movie(TrackSnapshot video, string? title, params (string Name, string Value)[] tags)
    {
        var file = TestData.MakeFile("English", video, TestData.Audio(1));
        file.Path = MoviePath;
        file.Snapshot.ContainerType = "Matroska";
        file.Snapshot.Title = title;
        file.Snapshot.GlobalTags = Tags(tags);
        return file;
    }

    private static string Show(FollowedTags.Result result) =>
        string.Join("; ", result.Updates.Select(u => $"{u.Name}={u.Value ?? "-"}"));

    [TestMethod]
    public void DvProfile_IsSpelledAsTagReleaseWritesIt()
    {
        Assert.AreEqual("7 FEL", FollowedTags.DvProfile(DvVideo("7", "FEL")));
        Assert.AreEqual("7 MEL", FollowedTags.DvProfile(DvVideo("7", "MEL")));
        Assert.AreEqual("7", FollowedTags.DvProfile(DvVideo("7", null)), "layer unread (no dovi_tool, MP4)");
        Assert.AreEqual("8", FollowedTags.DvProfile(DvVideo("8.1", null)), "no compatibility suffix, as dovi_tool says it");
        Assert.AreEqual("5", FollowedTags.DvProfile(DvVideo("5", null, null)));
        Assert.IsNull(FollowedTags.DvProfile(DvVideo(null, null)));
    }

    [TestMethod]
    public void HdrFormat_IsRadarrsWordWithHdr10PlusSpelledOut()
    {
        Assert.AreEqual("DV HDR10", FollowedTags.HdrFormat(DvVideo()));
        Assert.AreEqual("DV HDR10+", FollowedTags.HdrFormat(DvVideo(hdr: HdrInfo.Hdr10Plus)));
        Assert.AreEqual("DV", FollowedTags.HdrFormat(DvVideo("5", null, null)));
        Assert.AreEqual("DV SDR", FollowedTags.HdrFormat(DvVideo("8.2", null, null)));
        Assert.AreEqual("HDR10+", FollowedTags.HdrFormat(DvVideo(null, null, HdrInfo.Hdr10Plus)));
        Assert.IsNull(FollowedTags.HdrFormat(DvVideo(null, null, null)), "SDR");
    }

    [TestMethod]
    public void AMissingOrStaleDvProfileIsUpdated()
    {
        var missing = FollowedTags.Plan(Movie(DvVideo(), "The Matrix (1999)", ("TMDB", "movie/603"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")).Snapshot,
            MoviePath, null, null);
        Assert.AreEqual("DV_PROFILE=7 FEL", Show(missing));
        Assert.IsNull(missing.Updates.Single().Current, "listed as added");
        Assert.AreEqual("7 FEL", missing.Tags!.Single(t => t.Name == "DV_PROFILE").Value);

        var stale = FollowedTags.Plan(Movie(DvVideo(), "The Matrix (1999)", ("DV_PROFILE", "7 MEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")).Snapshot,
            MoviePath, null, null);
        Assert.AreEqual("DV_PROFILE=7 FEL", Show(stale));
        Assert.AreEqual("7 MEL", stale.Updates.Single().Current);

        var noLayer = FollowedTags.Plan(Movie(DvVideo(), "The Matrix (1999)", ("DV_PROFILE", "7"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")).Snapshot,
            MoviePath, null, null);
        Assert.AreEqual("DV_PROFILE=7 FEL", Show(noLayer), "Ripparr's fallback \"7\" gets its layer");
    }

    [TestMethod]
    public void TagsThatAlreadyMatchAreLeftAlone()
    {
        var same = FollowedTags.Plan(Movie(DvVideo(), "The Matrix (1999)", ("DV_PROFILE", "7 FEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")).Snapshot,
            MoviePath, null, null);
        Assert.IsFalse(same.HasUpdates);
        Assert.IsNull(same.Tags);

        // 8.1 is profile 8; a scan without the layer keeps "7 FEL"; HDR10+ is not taken back to HDR10;
        // PQ is HDR10; x265 is HEVC.
        Assert.AreEqual(0, FollowedTags.TagUpdates(Tags(("DV_PROFILE", "8.1"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")), DvVideo("8.1", null)).Count);
        Assert.AreEqual(0, FollowedTags.TagUpdates(Tags(("DV_PROFILE", "7 FEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "x265")), DvVideo("7", null)).Count);
        Assert.AreEqual(0, FollowedTags.TagUpdates(Tags(("HDR_FORMAT", "HDR10+"), ("VIDEO_CODEC", "HEVC")), DvVideo(null, null)).Count);
        Assert.AreEqual(0, FollowedTags.TagUpdates(Tags(("HDR_FORMAT", "HDR10Plus"), ("VIDEO_CODEC", "HEVC")), DvVideo(null, null, HdrInfo.Hdr10Plus)).Count);
        Assert.AreEqual(0, FollowedTags.TagUpdates(Tags(("HDR_FORMAT", "PQ"), ("VIDEO_CODEC", "HEVC")), DvVideo(null, null)).Count);
    }

    [TestMethod]
    public void DolbyVisionGoneTakesItsTagsWithIt()
    {
        var updates = FollowedTags.TagUpdates(Tags(("DV_PROFILE", "7 FEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC")),
            DvVideo(null, null));

        Assert.AreEqual("HDR_FORMAT=HDR10; DV_PROFILE=-", string.Join("; ", updates.Select(u => $"{u.Name}={u.Value ?? "-"}")));

        var avc = TestData.Video(0);
        avc.Codec = nameof(VideoCodec.Avc);
        var sdr = FollowedTags.TagUpdates(Tags(("HDR_FORMAT", "HDR10"), ("VIDEO_CODEC", "AVC")), avc);
        Assert.AreEqual("HDR_FORMAT", sdr.Single().Name);
        Assert.IsTrue(sdr.Single().Removes);
    }

    [TestMethod]
    public void AFileNeitherToolTaggedGetsNothingAdded()
    {
        var plain = FollowedTags.Plan(Movie(DvVideo(), null).Snapshot, MoviePath, null, null);

        Assert.IsFalse(plain.HasUpdates);
        Assert.AreEqual(0, plain.Warnings.Count, "no title check either");
    }

    [TestMethod]
    public void OnlyMatroskaFiles()
    {
        var file = Movie(DvVideo(), "The Matrix (1999)", ("TMDB", "movie/603"));
        file.Snapshot.ContainerType = "MP4";

        Assert.AreSame(FollowedTags.Result.None, FollowedTags.Plan(file.Snapshot, MoviePath, null, null));
    }

    [TestMethod]
    public void AHandEditedTagIsTheUsers()
    {
        var file = Movie(DvVideo(), "The Matrix (1999)", ("DV_PROFILE", "7 MEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"), ("TMDB", "movie/603"));

        var typed = FollowedTags.Plan(file.Snapshot, MoviePath, Tags(("DV_PROFILE", "7 MEL?"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"), ("TMDB", "movie/603")), null);
        Assert.IsFalse(typed.HasUpdates, "typed by hand");

        var otherEdit = FollowedTags.Plan(file.Snapshot, MoviePath, Tags(("DV_PROFILE", "7 MEL"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"), ("TMDB", "movie/604")), null);
        Assert.AreEqual("DV_PROFILE=7 FEL", Show(otherEdit), "another tag edited: DV_PROFILE still follows");
        Assert.AreEqual("movie/604", otherEdit.Tags!.Single(t => t.Name == "TMDB").Value);

        var removed = FollowedTags.Plan(file.Snapshot, MoviePath, Tags(("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"), ("TMDB", "movie/603")), null);
        Assert.IsFalse(removed.HasUpdates, "removed by hand");
    }

    [TestMethod]
    public void TheTitleFollowsTheEditionTag()
    {
        var tags = new[] { ("TMDB", "movie/603"), ("EDITION", "Director's Cut") };
        var noEdition = FollowedTags.Plan(Movie(TestData.Video(0), "Blade Runner (1982)", tags).Snapshot, MoviePath, null, null);
        Assert.AreEqual("Blade Runner (1982) - Director's Cut", noEdition.Title!.Value);

        var otherEdition = FollowedTags.Plan(Movie(TestData.Video(0), "Blade Runner (1982) - Final Cut", tags).Snapshot, MoviePath, null, null);
        Assert.AreEqual("Blade Runner (1982) - Director's Cut", otherEdition.Title!.Value);

        var colon = FollowedTags.Plan(Movie(TestData.Video(0), "Mission: Impossible - Dead Reckoning (2023) - Director's Cut", tags).Snapshot, MoviePath, null, null);
        Assert.IsNull(colon.Title, "already right, dash in the name and all");

        var typed = FollowedTags.Plan(Movie(TestData.Video(0), "Blade Runner (1982)", tags).Snapshot, MoviePath, null, "Blade Runner");
        Assert.IsNull(typed.Title, "a title typed by hand stays");
        StringAssert.Contains(typed.Warnings.Single(), "no (year)");
    }

    [TestMethod]
    public void TitleWarnings()
    {
        var tags = Tags(("TMDB", "movie/603"));

        StringAssert.Contains(FollowedTags.TitleWarnings("", tags, false).Single(), "no title");
        StringAssert.Contains(FollowedTags.TitleWarnings("The.Matrix.1999.2160p.UHD.BluRay.REMUX-FGT", tags, false).Single(), "release or file name");
        StringAssert.Contains(FollowedTags.TitleWarnings("Blade Runner (1982) - Final Cut", tags, false).Single(), "no EDITION tag");
        Assert.AreEqual(0, FollowedTags.TitleWarnings("The Matrix (1999)", tags, false).Count);
        Assert.AreEqual(0, FollowedTags.TitleWarnings("Show S01E02 - Pilot", tags, true).Count);
        StringAssert.Contains(FollowedTags.TitleWarnings("Pilot", tags, true).Single(), "season and episode");
        Assert.IsTrue(FollowedTags.IsEpisode(EpisodePath));
        Assert.IsFalse(FollowedTags.IsEpisode(MoviePath));
    }

    [TestMethod]
    public void ApplyTo_PutsTheUpdatesInThePlan_SoAProfileRunWritesThem()
    {
        var file = Movie(DvVideo(), "The Matrix (1999)", ("TMDB", "movie/603"), ("DV_PROFILE", "7"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"));
        var plan = new CustomConversionEditor(file).Build();
        Assert.AreEqual(ConversionPlanner.ConversionStrategy.Skip, ConversionPlanner.Plan(file.Snapshot, plan).Strategy);

        FollowedTags.ApplyTo(plan, file.Snapshot, file.Path);

        Assert.AreEqual("7 FEL", plan.GlobalTags!.Single(t => t.Name == "DV_PROFILE").Value);
        Assert.AreEqual(4, plan.GlobalTags!.Count, "the other tags are kept");
        Assert.AreEqual(ConversionPlanner.ConversionStrategy.MetadataEdit, ConversionPlanner.Plan(file.Snapshot, plan).Strategy);

        // Once written, the check after the edit finds nothing left to do.
        file.Snapshot.GlobalTags = plan.GlobalTags;
        Assert.AreEqual(ConversionPlanner.ConversionStrategy.Skip, ConversionPlanner.Plan(file.Snapshot, plan).Strategy);
        Assert.IsFalse(FollowedTags.ApplyTo(plan, file.Snapshot, file.Path).HasUpdates);
    }

    [TestMethod]
    public void Editor_ShowsTheUpdates_WithoutCountingThemAsEdits()
    {
        var file = Movie(DvVideo(), "The Matrix (1999)", ("TMDB", "movie/603"), ("HDR_FORMAT", "DV HDR10"), ("VIDEO_CODEC", "HEVC"));
        var editor = new CustomConversionEditor(file);

        Assert.AreEqual("DV_PROFILE=7 FEL", Show(editor.FollowUpdates));
        Assert.IsFalse(editor.IsEdited, "Add to Queue still runs the profile, which writes them too");

        var slot = editor.Tags.Single(t => t.Name == "DV_PROFILE");
        slot.Value = "7 MEL";
        Assert.IsFalse(editor.FollowUpdates.HasUpdates, "typed by hand: the user's value is kept");
    }
}

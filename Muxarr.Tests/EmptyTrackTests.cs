using System.Text;
using Arrkit.Processes;
using Arrkit.Subtitles;
using Muxarr.Core.Extensions;
using Muxarr.Core.FFmpeg;
using Muxarr.Data.Entities;
using Muxarr.Core.Models;
using Muxarr.Web.Components.Shared.Modals;
using Muxarr.Web.Components.Shared.TrackChecks;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>Empty subtitle tracks (statistics tags, sample, whole track) and checking every ticked track.</summary>
[TestClass]
public class EmptyTrackTests
{
    private string _folder = null!;

    [TestInitialize]
    public void Setup()
    {
        _folder = Path.Combine(Path.GetTempPath(), "muxarr-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [TestMethod]
    public void Frames_ReadsTheStatisticsTags()
    {
        const string json = """
            {"streams": [
              {"index": 0, "codec_type": "video", "tags": {"NUMBER_OF_FRAMES": "1000"}},
              {"index": 2, "codec_type": "subtitle", "tags": {"NUMBER_OF_FRAMES-eng": "0"}},
              {"index": 3, "codec_type": "subtitle", "tags": {"language": "fre"}},
              {"index": 4, "codec_type": "subtitle", "tags": {"NUMBER_OF_FRAMES": "17"}}
            ]}
            """;

        var frames = TrackStatistics.Frames(json);

        Assert.AreEqual(1000, frames[0]);
        Assert.AreEqual(0, frames[2]);
        Assert.IsFalse(frames.ContainsKey(3), "no tag, no count");
        Assert.AreEqual(17, frames[4]);
        Assert.IsEmpty(TrackStatistics.Frames("ffprobe: Invalid data found"));
        Assert.IsEmpty(TrackStatistics.Frames(null));
    }

    [TestMethod]
    public void Captions_PictureCaptionsAreTwoPackets()
    {
        Assert.AreEqual(9, TrackStatistics.Captions(17, pictures: true));
        Assert.AreEqual(17, TrackStatistics.Captions(17, pictures: false));
        Assert.AreEqual(0, TrackStatistics.Captions(0, pictures: true));
    }

    [TestMethod]
    public void TheTableShowsAnEmptyTrackWithoutAnyCheck()
    {
        var file = MakeFile("English", Video(0), Sub(1, "English", nameof(SubtitleCodec.Pgs)), Sub(2, "French", nameof(SubtitleCodec.Pgs)),
            Sub(3, "German", nameof(SubtitleCodec.Pgs)), Sub(4, "Spanish", nameof(SubtitleCodec.Pgs), forced: true));
        file.Snapshot.DurationMs = 2 * 3600_000;
        file.ProbeOutput = """
            {"streams": [
              {"index": 1, "tags": {"NUMBER_OF_FRAMES": "0"}},
              {"index": 2, "tags": {"NUMBER_OF_FRAMES": "1800"}},
              {"index": 3, "tags": {"NUMBER_OF_FRAMES": "8"}},
              {"index": 4, "tags": {"NUMBER_OF_FRAMES": "8"}}
            ]}
            """;
        var session = new TrackCheckSession(file);
        var track = (int index) => file.Snapshot.Tracks.Single(t => t.Index == index);

        Assert.AreEqual(0, session.TaggedCaptions(track(1)));
        Assert.IsTrue(TrackCheckResult.TagHint(session, track(1)), "empty");
        Assert.IsFalse(TrackCheckResult.TagHint(session, track(2)), "900 captions: a full track");
        Assert.IsTrue(TrackCheckResult.TagHint(session, track(3)), "4 captions in a film: forced only or nearly empty");
        Assert.IsFalse(TrackCheckResult.TagHint(session, track(4)), "a forced track may have 4 captions");
    }

    [TestMethod]
    public void TheForcedPresetSetsTheFlag()
    {
        var file = MakeFile("English", Video(0), Sub(1, "English"));
        var editor = new CustomConversionEditor(file);

        editor.ApplyPresets(new Dictionary<int, TrackFlagPreset> { [1] = new(Forced: true) });

        Assert.IsTrue(editor.Tracks.Single(t => t.Index == 1).IsForced);
    }

    [TestMethod]
    public async Task MkvmergeTagsAnEmptyTrack_AndTheChecksFindIt()
    {
        await Require("ffmpeg", "-version");
        await Require("mkvmerge", "--version");
        var full = Path.Combine(_folder, "full.srt");
        await File.WriteAllTextAsync(full, Srt.Write(Enumerable.Range(0, 50)
            .Select(i => new SrtCue(TimeSpan.FromSeconds(i * 2), TimeSpan.FromSeconds(i * 2 + 1), $"Line {i}"))), Encoding.UTF8);
        var empty = Path.Combine(_folder, "empty.srt");
        await File.WriteAllTextAsync(empty, "", Encoding.UTF8);
        var video = Path.Combine(_folder, "video.mkv");
        await Run("ffmpeg", "-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=100", "-c:v", "libx264", video);
        var mkv = Path.Combine(_folder, "film.mkv");
        await Run("mkvmerge", "-o", mkv, video, full, empty);

        var probe = await FFmpeg.GetStreamInfo(mkv);
        var frames = TrackStatistics.Frames(probe.Output);
        Assert.AreEqual(50, frames[1], "the full track");
        Assert.AreEqual(0, frames[2], "the empty track");

        var file = MakeFile("English", Video(0), Sub(1, "English"), Sub(2, "French"));
        file.Path = mkv;
        file.Snapshot.DurationMs = 100_000;
        file.ProbeOutput = probe.Output;
        using var session = new TrackCheckSession(file);
        var tracks = file.Snapshot.Tracks.Where(TrackCheckSession.CanRead).ToList();

        await session.CheckAll(tracks, whole: true);

        Assert.AreEqual(50, session.StateOf(1).Captions);
        Assert.IsFalse(session.StateOf(1).Empty);
        Assert.IsNotNull(session.StateOf(1).Guess, "the SDH check ran on every caption");
        Assert.IsTrue(session.StateOf(2).Empty);
        Assert.AreEqual(0, session.StateOf(2).Captions);
        Assert.IsNull(session.AllStatus, "done");

        await session.CheckAll(tracks, whole: false);
        Assert.IsTrue(session.StateOf(2).Empty, "no caption in the slices either");
        Assert.IsNull(session.StateOf(2).Captions, "a sample gives no exact count");
    }

    private static async Task Require(string tool, string argument)
    {
        if (!(await ToolRunner.RunAsync(tool, [argument], TimeSpan.FromSeconds(10))).Success)
        {
            Assert.Inconclusive($"{tool} is not on PATH.");
        }
    }

    private static async Task Run(string tool, params string[] arguments)
    {
        var result = await ToolRunner.RunAsync(tool, arguments, TimeSpan.FromMinutes(1));
        Assert.IsTrue(result.Success, result.Error + result.Output);
    }
}

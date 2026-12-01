using Muxarr.Core.FFmpeg;

namespace Muxarr.Tests;

/// <summary>Track sizes from the statistics tags in the ffprobe output, no read of the file.</summary>
[TestClass]
public class TrackSizesTests
{
    private static string Probe(long fileSize, params (int Index, long? Bytes)[] streams) =>
        "{\"streams\": [" + string.Join(",", streams.Select(s =>
            $"{{\"index\": {s.Index}, \"tags\": {{" +
            (s.Bytes is { } b
                ? $"\"NUMBER_OF_BYTES-eng\": \"{b}\", \"_STATISTICS_WRITING_APP\": \"mkvmerge v97.0 ('You Don't Have A Clue') 64-bit\", \"_STATISTICS_WRITING_DATE_UTC\": \"2026-03-31 09:45:54\""
                : "\"title\": \"x\"") + "}}")) +
        $"], \"format\": {{\"size\": \"{fileSize}\"}}}}";

    [TestMethod]
    public void ReadsEachTracksBytes_AndWhoWroteThem()
    {
        var sizes = TrackStatistics.Sizes(Probe(1_000_000, (0, 900_000), (1, 95_000)));

        Assert.AreEqual(900_000, sizes.Bytes[0]);
        Assert.AreEqual(95_000, sizes.Bytes[1]);
        Assert.IsTrue(sizes.AddsUp);
        Assert.AreEqual("From the statistics tags mkvmerge v97.0 wrote on 2026-03-31 09:45:54 UTC.", sizes.Source);
    }

    [TestMethod]
    public void TagsThatNoLongerAddUp_AreMarked()
    {
        // ffmpeg dropped a track but copied the old tags of the others: they still claim the old sizes.
        var sizes = TrackStatistics.Sizes(Probe(500_000, (0, 900_000), (1, 95_000)));

        Assert.IsFalse(sizes.AddsUp);
        StringAssert.Contains(sizes.Source, "may be off");
    }

    [TestMethod]
    public void ATrackWithoutTags_CannotTell()
    {
        var sizes = TrackStatistics.Sizes(Probe(1_000_000, (0, 900_000), (1, null)));

        Assert.AreEqual(1, sizes.Bytes.Count);
        Assert.IsNull(sizes.AddsUp);
    }

    [TestMethod]
    public void NotJson_GivesNothing()
    {
        Assert.AreEqual(0, TrackStatistics.Sizes("ffprobe failed").Bytes.Count);
        Assert.AreEqual(0, TrackStatistics.Sizes(null).Bytes.Count);
    }

}

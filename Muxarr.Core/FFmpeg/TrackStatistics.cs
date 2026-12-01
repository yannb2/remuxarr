using Muxarr.Core.Utilities;

namespace Muxarr.Core.FFmpeg;

/// <summary>
/// The statistics tags mkvmerge and MakeMKV write for each track (NUMBER_OF_FRAMES), read from the
/// ffprobe output the scan keeps. For a subtitle track that is its packet count, so an empty track
/// shows without reading the file. A file written without them (ffmpeg, some encoders) has none.
/// </summary>
public static class TrackStatistics
{
    /// <summary>NUMBER_OF_FRAMES by stream index; empty when the output has none or is not ffprobe JSON.</summary>
    public static Dictionary<int, long> Frames(string? ffprobeOutput)
    {
        var frames = new Dictionary<int, long>();
        if (string.IsNullOrWhiteSpace(ffprobeOutput) || !ffprobeOutput.TrimStart().StartsWith('{'))
        {
            return frames;
        }

        FFprobeResult? probe;
        try
        {
            probe = JsonHelper.Deserialize<FFprobeResult>(ffprobeOutput);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException)
        {
            return frames;
        }

        foreach (var stream in probe?.Streams ?? [])
        {
            // ffprobe names it NUMBER_OF_FRAMES, or NUMBER_OF_FRAMES-eng with a language on the tag.
            var value = stream.Tags?
                .Where(t => t.Key.Equals("NUMBER_OF_FRAMES", StringComparison.OrdinalIgnoreCase)
                            || t.Key.StartsWith("NUMBER_OF_FRAMES-", StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Value)
                .FirstOrDefault();
            if (long.TryParse(value, out var count))
            {
                frames[stream.Index] = count;
            }
        }

        return frames;
    }

    /// <summary>
    /// Each track's size from the statistics tags (NUMBER_OF_BYTES), with who wrote them and when,
    /// and whether they add up to the file's size. No read of the file: the tags are in the scan's
    /// ffprobe output. A tool that rewrites the file without mkvmerge (ffmpeg) copies the old tags,
    /// so numbers that no longer add up to the file are marked as such.
    /// </summary>
    public static TrackSizes Sizes(string? ffprobeOutput)
    {
        var none = new TrackSizes(new Dictionary<int, long>(), null, null, null);
        if (string.IsNullOrWhiteSpace(ffprobeOutput) || !ffprobeOutput.TrimStart().StartsWith('{'))
        {
            return none;
        }

        FFprobeResult? probe;
        try
        {
            probe = JsonHelper.Deserialize<FFprobeResult>(ffprobeOutput);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException)
        {
            return none;
        }

        if (probe == null)
        {
            return none;
        }

        var bytes = new Dictionary<int, long>();
        string? app = null, date = null;
        foreach (var stream in probe.Streams)
        {
            if (long.TryParse(Tag(stream.Tags, "NUMBER_OF_BYTES"), out var count))
            {
                bytes[stream.Index] = count;
                app ??= Tag(stream.Tags, "_STATISTICS_WRITING_APP");
                date ??= Tag(stream.Tags, "_STATISTICS_WRITING_DATE_UTC");
            }
        }

        // Matroska adds well under 1 % around the streams; tags of an earlier mux miss by far more.
        bool? addsUp = null;
        if (bytes.Count > 0 && bytes.Count == probe.Streams.Count
            && long.TryParse(probe.Format?.Size, out var fileSize) && fileSize > 0)
        {
            var total = bytes.Values.Sum();
            addsUp = total <= fileSize && total >= fileSize * 0.97;
        }

        return new TrackSizes(bytes, app, date, addsUp);
    }

    // "NUMBER_OF_BYTES", or "NUMBER_OF_BYTES-eng" with a language on the tag.
    private static string? Tag(Dictionary<string, string>? tags, string name) => tags?
        .Where(t => t.Key.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || t.Key.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase))
        .Select(t => t.Value)
        .FirstOrDefault();

    /// <summary>
    /// About how many captions a subtitle track holds: a picture caption (PGS) is two packets, the
    /// one that shows it and the one that clears it; a text caption is one.
    /// </summary>
    public static long Captions(long frames, bool pictures) => pictures ? (frames + 1) / 2 : frames;
}

/// <summary>
/// Track sizes from the statistics tags, by stream index. <see cref="AddsUp"/>: the sizes add up to
/// the file (true), do not (false: tags from before the file was rewritten), or can't be told (null:
/// a track has no tag, or the file size is unknown).
/// </summary>
public sealed record TrackSizes(IReadOnlyDictionary<int, long> Bytes, string? WrittenBy, string? WrittenOn, bool? AddsUp)
{
    /// <summary>"From the statistics tags mkvmerge v97.0 wrote on 2026-03-31 09:45:54 UTC."</summary>
    public string Source =>
        "From the statistics tags" + (WrittenBy is { } app ? $" {app.Split(" (")[0]} wrote" : "") +
        (WrittenOn is { } date ? $" on {date} UTC" : "") + "." +
        (AddsUp == false ? " They don't add up to the file's size: the file was rewritten after they were written, so the sizes may be off." : "");
}

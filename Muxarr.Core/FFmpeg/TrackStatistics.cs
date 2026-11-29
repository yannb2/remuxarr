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
    /// About how many captions a subtitle track holds: a picture caption (PGS) is two packets, the
    /// one that shows it and the one that clears it; a text caption is one.
    /// </summary>
    public static long Captions(long frames, bool pictures) => pictures ? (frames + 1) / 2 : frames;
}

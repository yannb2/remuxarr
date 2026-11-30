using Microsoft.Extensions.Logging;
using Muxarr.Core.Language;
using Muxarr.Core.MkvToolNix;
using Muxarr.Core.Models;
using Muxarr.Core.Utilities;
using Muxarr.Data.Entities;

namespace Muxarr.Data.Extensions;

/// <summary>
/// Keeps the track names a file arrived with. One hidden <see cref="SidecarName"/>
/// per folder holds an entry per media file; the database keeps a copy on the
/// file's row. Entries follow a file by name, and by size and duration when an
/// arr renames it, so a new release under a new name starts a fresh entry.
/// </summary>
public static class TrackNameBackups
{
    public const string SidecarName = ".muxarr-tracks.json";

    /// <summary>How long an entry whose file is gone is kept, in case the file comes back.</summary>
    public static readonly TimeSpan KeepMissingFor = TimeSpan.FromDays(30);

    /// <summary>An unchanged file only touches its sidecar this often, to keep its entry from being pruned.</summary>
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(7);

    // A remux by Remuxarr can trim a few frames; a different release of the same
    // title almost never lands this close.
    private const long DurationToleranceMs = 5_000;

    /// <summary>True when the stored copy no longer describes the file and the sidecar needs a visit.</summary>
    public static bool NeedsSync(TrackNameBackup? stored, string path, long size, DateTime now,
        bool hasChapters = false, IReadOnlyList<FileTag>? currentTags = null)
    {
        return stored == null
               || stored.FileName != Path.GetFileName(path)
               || stored.Size != size
               || now - stored.LastSeen > RefreshAfter
               // An entry from before chapters were backed up gets them once.
               || (hasChapters && stored.Chapters.Count == 0)
               || TagsChanged(stored.GlobalTags, currentTags);
    }

    /// <summary>True when the file has global tags and they differ from the backed-up ones.</summary>
    public static bool TagsChanged(IReadOnlyList<FileTag> stored, IReadOnlyList<FileTag>? current)
    {
        if (current is not { Count: > 0 })
        {
            return false;
        }

        return stored.Count != current.Count
               || stored.Where((t, i) => t.Name != current[i].Name || t.Value != current[i].Value).Any();
    }

    /// <summary>
    /// Finds or creates the entry for the file at <paramref name="path"/>, writes the
    /// folder's sidecar and returns the entry for the database. Names are only ever
    /// taken once: from the sidecar, then the stored copy, then
    /// <paramref name="firstSeenTracks"/> (the file before Remuxarr first converted it),
    /// then the tracks as they are now.
    /// </summary>
    public static TrackNameBackup Sync(string path, long size, long durationMs,
        IReadOnlyList<IMediaTrack> currentTracks, IReadOnlyList<IMediaTrack>? firstSeenTracks,
        TrackNameBackup? stored, DateTime now, ILogger? logger = null,
        IReadOnlyList<ChapterInfo>? currentChapters = null, IReadOnlyList<ChapterInfo>? firstSeenChapters = null,
        IReadOnlyList<FileTag>? currentTags = null)
    {
        var directory = Path.GetDirectoryName(path) ?? ".";
        var fileName = Path.GetFileName(path);
        var sidecar = Load(directory, logger);

        bool Exists(string name) => File.Exists(Path.Combine(directory, name));

        var entry = sidecar == null ? null : FindEntry(sidecar, fileName, size, durationMs, Exists);
        if (entry == null && stored != null && SameFile(stored, fileName, size, durationMs))
        {
            entry = Copy(stored);
            sidecar?.Files.Add(entry);
        }

        var chapters = firstSeenChapters is { Count: > 0 } ? firstSeenChapters : currentChapters;
        if (entry == null)
        {
            entry = Capture(firstSeenTracks ?? currentTracks, now, chapters);
            sidecar?.Files.Add(entry);
        }
        else if (entry.Chapters.Count == 0 && chapters is { Count: > 0 })
        {
            // Entries written before chapters were backed up: take them once.
            entry.Chapters = CopyChapters(chapters);
        }

        // Tags follow the file: the latest set is kept, and a file without tags never wipes them.
        if (TagsChanged(entry.GlobalTags, currentTags))
        {
            entry.GlobalTags = currentTags!.Select(t => new FileTag { Name = t.Name, Value = t.Value }).ToList();
        }

        // A different file under this name (a new release kept the old name) replaces the old entry.
        sidecar?.Files.RemoveAll(e => e.FileName == fileName && !ReferenceEquals(e, entry));

        entry.FileName = fileName;
        entry.Size = size;
        entry.DurationMs = durationMs;
        entry.LastSeen = now;

        if (sidecar != null)
        {
            Prune(sidecar, Exists, now);
            Save(directory, sidecar, logger);
        }

        return Copy(entry);
    }

    private static List<ChapterInfo> CopyChapters(IEnumerable<ChapterInfo> chapters)
    {
        return chapters
            .Select(c => new ChapterInfo { StartMs = c.StartMs, EndMs = c.EndMs, Title = c.Title })
            .ToList();
    }

    public static TrackNameBackup Capture(IEnumerable<IMediaTrack> tracks, DateTime now,
        IEnumerable<ChapterInfo>? chapters = null)
    {
        return new TrackNameBackup
        {
            FirstSeen = now,
            LastSeen = now,
            Chapters = CopyChapters(chapters ?? []),
            Tracks = tracks
                .OrderBy(t => t.Index)
                .Select(t => new OriginalTrack
                {
                    Index = t.Index,
                    Type = t.Type,
                    Codec = t.Codec,
                    LanguageCode = t.LanguageCode,
                    LanguageName = t.LanguageName,
                    AudioChannels = t.AudioChannels,
                    // Flags as Remuxarr will read them, name included, so the
                    // converted track still pairs up after the name is gone.
                    IsForced = t.IsForced || TrackNameFlags.ContainsForced(t.Name),
                    IsHearingImpaired = t.IsHearingImpaired || TrackNameFlags.ContainsHearingImpaired(t.Name),
                    IsCommentary = t.IsCommentary || TrackNameFlags.ContainsCommentary(t.Name),
                    Name = string.IsNullOrWhiteSpace(t.Name) ? null : t.Name
                })
                .ToList()
        };
    }

    /// <summary>
    /// The entry for a file: one under the same name, else one whose file is gone
    /// and which matches on size and duration (an arr rename keeps both).
    /// </summary>
    public static TrackNameBackup? FindEntry(TrackNameSidecar sidecar, string fileName, long size, long durationMs,
        Func<string, bool> fileExists)
    {
        var byName = sidecar.Files.FirstOrDefault(e => e.FileName == fileName);
        if (byName != null)
        {
            return SameFile(byName, fileName, size, durationMs) ? byName : null;
        }

        return sidecar.Files.FirstOrDefault(e =>
            e.Size == size && CloseDuration(e.DurationMs, durationMs) && !fileExists(e.FileName));
    }

    /// <summary>
    /// Same name and near the same length is the same file, even after a remux
    /// changed its size. Same size and length is the same file under a new name.
    /// </summary>
    private static bool SameFile(TrackNameBackup entry, string fileName, long size, long durationMs)
    {
        if (!CloseDuration(entry.DurationMs, durationMs))
        {
            return false;
        }

        return entry.FileName == fileName || entry.Size == size;
    }

    private static bool CloseDuration(long a, long b)
    {
        return a <= 0 || b <= 0 || Math.Abs(a - b) <= DurationToleranceMs;
    }

    /// <summary>Drops entries whose file has been gone for longer than <see cref="KeepMissingFor"/>.</summary>
    public static int Prune(TrackNameSidecar sidecar, Func<string, bool> fileExists, DateTime now)
    {
        return sidecar.Files.RemoveAll(e => now - e.LastSeen > KeepMissingFor && !fileExists(e.FileName));
    }

    /// <summary>
    /// Pairs each current track with the original it came from, by index. Tracks
    /// may have been dropped, reordered, relabelled or flagged since, so the
    /// match loosens in passes and takes originals in their source order. Every
    /// pass but the last keeps the language: a remux that writes fr-CA for a "fre"
    /// track still finds its French original, never the Czech one before it. A track
    /// whose language changed by hand only pairs up when one original is left that
    /// could be it; no guess is better than another track's name.
    /// </summary>
    public static Dictionary<int, OriginalTrack> MatchTracks(IEnumerable<IMediaTrack> current,
        IReadOnlyList<OriginalTrack>? originals)
    {
        var result = new Dictionary<int, OriginalTrack>();
        if (originals is not { Count: > 0 })
        {
            return result;
        }

        var tracks = current.OrderBy(t => t.Index).ToList();
        var used = new HashSet<OriginalTrack>(ReferenceEqualityComparer.Instance);

        static bool Kind(IMediaTrack t, OriginalTrack o) =>
            t.Type == o.Type && t.Codec == o.Codec && t.AudioChannels == o.AudioChannels;

        static bool Flags(IMediaTrack t, OriginalTrack o) =>
            t.IsForced == o.IsForced && t.IsCommentary == o.IsCommentary;

        Func<IMediaTrack, OriginalTrack, bool>[] passes =
        [
            (t, o) => Kind(t, o) && Flags(t, o) && t.IsHearingImpaired == o.IsHearingImpaired
                      && string.Equals(t.LanguageCode, o.LanguageCode, StringComparison.OrdinalIgnoreCase),
            // The same language under another code: fr-CA written for a "fre" track named "Canadian".
            (t, o) => Kind(t, o) && Flags(t, o) && t.IsHearingImpaired == o.IsHearingImpaired && SameVariant(t, o),
            (t, o) => Kind(t, o) && Flags(t, o) && t.IsHearingImpaired == o.IsHearingImpaired && SameBase(t, o),
            // SDH read off the name or set from a check since.
            (t, o) => Kind(t, o) && Flags(t, o) && SameBase(t, o),
            // Language resolved from "und".
            (t, o) => Kind(t, o) && Flags(t, o) && Undetermined(o),
        ];

        foreach (var pass in passes)
        {
            foreach (var track in tracks.Where(t => !result.ContainsKey(t.Index)))
            {
                var match = originals.FirstOrDefault(o => !used.Contains(o) && pass(track, o));
                if (match != null)
                {
                    result[track.Index] = match;
                    used.Add(match);
                }
            }
        }

        // A language set by hand: only when one original of that kind is left and one track wants it.
        foreach (var track in tracks.Where(t => !result.ContainsKey(t.Index)))
        {
            var left = originals.Where(o => !used.Contains(o) && Kind(track, o)).ToList();
            var rivals = tracks.Count(t => !result.ContainsKey(t.Index) && t.Type == track.Type
                                           && t.Codec == track.Codec && t.AudioChannels == track.AudioChannels);
            if (left.Count == 1 && rivals == 1)
            {
                result[track.Index] = left[0];
                used.Add(left[0]);
            }
        }

        return result;
    }

    // The original's language as its name told it: "French (Parisian)" on a "fre" track is French (France).
    private static bool SameVariant(IMediaTrack track, OriginalTrack original)
    {
        var before = IsoLanguage.Find(string.IsNullOrEmpty(original.LanguageName) ? original.LanguageCode : original.LanguageName);
        before = LanguageVariants.Detect(original.Name, before) ?? before;
        return before != IsoLanguage.Unknown && before.Equals(IsoLanguage.Find(track.LanguageName));
    }

    private static bool SameBase(IMediaTrack track, OriginalTrack original)
    {
        var current = IsoLanguage.Find(track.LanguageName);
        var before = IsoLanguage.Find(original.LanguageName);
        if (current == IsoLanguage.Unknown)
        {
            current = IsoLanguage.Find(track.LanguageCode);
        }

        if (before == IsoLanguage.Unknown)
        {
            before = IsoLanguage.Find(original.LanguageCode);
        }

        return current != IsoLanguage.Unknown && current.Base.Equals(before.Base);
    }

    private static bool Undetermined(OriginalTrack original)
    {
        var language = IsoLanguage.Find(string.IsNullOrEmpty(original.LanguageName) ? original.LanguageCode : original.LanguageName);
        return language == IsoLanguage.Unknown || language.Name == IsoLanguage.UndeterminedName
               || string.IsNullOrEmpty(original.LanguageCode)
               || string.Equals(original.LanguageCode, "und", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sets <see cref="TrackSnapshot.OriginalName"/> on copies of the file's tracks.</summary>
    public static void AttachOriginalNames(this IEnumerable<TrackSnapshot> tracks, TrackNameBackup? backup,
        IEnumerable<IMediaTrack> allTracks)
    {
        if (backup is not { Tracks.Count: > 0 })
        {
            return;
        }

        var matches = MatchTracks(allTracks, backup.Tracks);
        foreach (var track in tracks)
        {
            track.OriginalName = matches.TryGetValue(track.Index, out var original) ? original.Name : null;
        }
    }

    /// <summary>The original name of one track, or null when unknown.</summary>
    public static string? OriginalNameFor(this TrackNameBackup? backup, IMediaTrack track,
        IEnumerable<IMediaTrack> allTracks)
    {
        if (backup == null)
        {
            return null;
        }

        return MatchTracks(allTracks, backup.Tracks).TryGetValue(track.Index, out var original)
            ? original.Name
            : null;
    }

    /// <summary>Reads the folder's sidecar. Missing gives an empty one; unreadable gives null so it is never overwritten.</summary>
    public static TrackNameSidecar? Load(string directory, ILogger? logger = null)
    {
        var file = Path.Combine(directory, SidecarName);
        if (!File.Exists(file))
        {
            return Directory.Exists(directory) ? new TrackNameSidecar() : null;
        }

        try
        {
            return JsonHelper.Deserialize<TrackNameSidecar>(File.ReadAllText(file)) ?? new TrackNameSidecar();
        }
        catch (Exception e)
        {
            logger?.LogWarning(e, "Track name backup '{File}' could not be read; leaving it untouched", file);
            return null;
        }
    }

    public static void Save(string directory, TrackNameSidecar sidecar, ILogger? logger = null)
    {
        var file = Path.Combine(directory, SidecarName);
        var temp = file + ".tmp";

        try
        {
            if (sidecar.Files.Count == 0)
            {
                File.Delete(file);
                return;
            }

            File.WriteAllText(temp, JsonHelper.SerializeIndented(sidecar));
            File.Move(temp, file, true);
        }
        catch (Exception e)
        {
            logger?.LogWarning(e, "Track name backup '{File}' could not be written", file);
            try
            {
                File.Delete(temp);
            }
            catch
            {
                // Nothing more to do; the next scan tries again.
            }
        }
    }

    private static TrackNameBackup Copy(TrackNameBackup source)
    {
        return JsonHelper.Deserialize<TrackNameBackup>(JsonHelper.Serialize(source))!;
    }
}

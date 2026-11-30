using Arrkit.Processes;
using Arrkit.Subtitles;
using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.MkvToolNix;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;

namespace Muxarr.Web.Services;

// "Add an SRT without SDH" (subtitle setting): a language whose kept full
// subtitles are all SDH gets an SRT of its PGS track with the SDH text taken
// out, read with Tesseract, as Ripparr does when it rips a disc.
public static class SdhFreeSrt
{
    // SourceIndex: the PGS track to read. Name and BeforeIndex come from running
    // the profile on the file as if the SRT were already in it, so the next scan
    // finds it named and placed as the profile wants and leaves it alone.
    public sealed record Candidate(int SourceIndex, string LanguageCode, string Name, int BeforeIndex);

    public static List<Candidate> Find(MediaFile file, ConversionPlan target, Profile? profile)
    {
        if (profile?.SubtitleSettings is not { AddSrtWithoutSdh: true }
            || file.Snapshot.ContainerType.ToContainerFamily() != ContainerFamily.Matroska)
        {
            return [];
        }

        var full = FullTracks(file, target);

        // Placed as the profile would place it on the file with the names, languages and flags
        // this plan gives (SDH, Forced or Commentary just set in the Tracks table counts, not
        // only the file's own), so it lands where the table now puts the tracks around it.
        var planned = WithPlanFlags(file, target);

        var candidates = new List<Candidate>();
        foreach (var language in full.GroupBy(x => Base(x.Language)))
        {
            if (language.Key is "" or "und" || !language.All(x => x.Sdh))
            {
                continue;
            }

            var pgs = language.FirstOrDefault(x => SubtitleCodecExtensions.ParseSubtitleCodec(x.Source.Codec) == SubtitleCodec.Pgs);
            if (pgs.Plan == null)
            {
                continue;
            }

            var placed = PlaceByProfile(planned, target, profile, pgs.Source, pgs.Language);
            if (placed != null)
            {
                candidates.Add(placed with { SourceIndex = pgs.Source.Index });
            }
        }

        return candidates;
    }

    // The subtitle tracks the plan keeps that are neither forced, commentary nor special.
    private static List<(TrackPlan Plan, TrackSnapshot Source, string Language, bool Sdh)> FullTracks(
        MediaFile file, ConversionPlan target)
    {
        var source = file.Snapshot.Tracks.GroupBy(t => t.Index).ToDictionary(g => g.Key, g => g.First());
        return target.Tracks
            .Where(t => t.Type == MediaTrackType.Subtitles && source.ContainsKey(t.Index))
            .Select(t => (Plan: t, Source: source[t.Index]))
            .Where(x => !(x.Plan.IsForced ?? x.Source.IsForced) && !(x.Plan.IsCommentary ?? x.Source.IsCommentary))
            // A trivia or sing-along track is no copy of the dialogue to check for SDH.
            .Where(x => SpecialTrackWords.Label(x.Plan.Name) == null && !x.Source.IsSpecial())
            .Select(x => (x.Plan, x.Source,
                Language: x.Plan.LanguageCode ?? x.Source.LanguageCode,
                Sdh: x.Plan.IsHearingImpaired ?? x.Source.IsHearingImpaired))
            .ToList();
    }

    /// <summary>
    /// PGS tracks to check before <see cref="Find"/>, as Ripparr does: discs often leave the SDH
    /// flag off (French "SME" tracks are usually just "Français"), so a language whose kept full
    /// tracks are all SDH or unflagged PGS gets its unflagged PGS tracks sampled. A language with
    /// a plain text track, or none in a known language, is left alone.
    /// </summary>
    public static List<TrackSnapshot> TracksToCheck(MediaFile file, ConversionPlan target, Profile? profile)
    {
        if (profile?.SubtitleSettings is not { AddSrtWithoutSdh: true }
            || file.Snapshot.ContainerType.ToContainerFamily() != ContainerFamily.Matroska)
        {
            return [];
        }

        var check = new List<TrackSnapshot>();
        foreach (var language in FullTracks(file, target).GroupBy(x => Base(x.Language)))
        {
            if (language.Key is "" or "und")
            {
                continue;
            }

            var unknown = language.Where(x => !x.Sdh).ToList();
            if (unknown.Count > 0 && unknown.All(x => IsPgs(x.Source)))
            {
                check.AddRange(unknown.Select(x => x.Source));
            }
        }

        return check;
    }

    /// <summary>
    /// Reads a sample of each track (Ripparr's SDH check: 120 captions from slices spread over
    /// the film), or every caption with <paramref name="whole"/> (the profile's "Check the whole
    /// track"), and returns the indexes of the ones that are SDH. <paramref name="progress"/> gets
    /// the share of the tracks done, 0 to 1, while a whole track is read.
    /// </summary>
    public static async Task<HashSet<int>> CheckSdhAsync(MediaFile file, IEnumerable<TrackSnapshot> tracks,
        string workFolder, Action<string> log, CancellationToken token, bool whole = false, Action<double>? progress = null)
    {
        var sdh = new HashSet<int>();
        var list = tracks.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var track = list[i];
            var folder = Path.Combine(workFolder, $"check{track.Index}");
            Directory.CreateDirectory(folder);
            var duration = track.DurationMs > 0 ? track.DurationMs : file.Snapshot.DurationMs;
            var read = whole ? "the whole track" : "a sample";
            var sample = whole
                ? await TrackSampler.WholeTrackAsync(file.Path, track.Index, track.Codec, folder, token)
                : await TrackSampler.SubtitlesAsync(file.Path, track.Index, track.Codec, duration, folder, token);
            if (sample.Count == 0)
            {
                log($"Track {track.Index} ({track.LanguageCode}) is not flagged SDH and no captions were found in {read}: left as it is.");
                continue;
            }

            var done = i;
            var captions = whole
                ? await TrackSampler.ReadAllAsync(sample, track.LanguageCode, "tesseract", folder,
                    p => progress?.Invoke((done + p) / list.Count), token)
                : await TrackSampler.ReadAsync(sample, track.LanguageCode, "tesseract", folder, token);
            var guess = SubtitleClassifier.Guess(captions, false);
            log($"Track {track.Index} ({track.LanguageCode}) is not flagged SDH; checked {read}: {guess.Reason}. " +
                (guess.Sdh ? "It is SDH." : "Not SDH."));
            if (guess.Sdh)
            {
                sdh.Add(track.Index);
            }
        }

        return sdh;
    }

    /// <summary>A copy of the file, for planning, with these tracks flagged SDH.</summary>
    public static MediaFile WithSdhFlags(MediaFile file, IReadOnlySet<int> indexes)
    {
        return CopyWith(file, file.Snapshot.Tracks.Select(t =>
        {
            var copy = Copy(t);
            copy.IsHearingImpaired |= indexes.Contains(t.Index);
            return copy;
        }).ToList());
    }

    /// <summary>
    /// A copy of the file, for planning, with the names, languages and flags the plan sets on its
    /// tracks (what a custom conversion's Tracks table will write).
    /// </summary>
    public static MediaFile WithPlanFlags(MediaFile file, ConversionPlan target)
    {
        var planned = target.Tracks.GroupBy(t => t.Index).ToDictionary(g => g.Key, g => g.First());
        return CopyWith(file, file.Snapshot.Tracks.Select(t =>
        {
            var copy = Copy(t);
            if (!planned.TryGetValue(t.Index, out var plan) || plan.Type != t.Type)
            {
                return copy;
            }

            copy.Name = plan.Name ?? copy.Name;
            copy.IsForced = plan.IsForced ?? copy.IsForced;
            copy.IsHearingImpaired = plan.IsHearingImpaired ?? copy.IsHearingImpaired;
            copy.IsCommentary = plan.IsCommentary ?? copy.IsCommentary;
            copy.IsVisualImpaired = plan.IsVisualImpaired ?? copy.IsVisualImpaired;
            copy.IsDefault = plan.IsDefault ?? copy.IsDefault;
            if (plan.LanguageCode is { } code && IsoLanguage.Find(code) is var iso && iso != IsoLanguage.Unknown)
            {
                copy.LanguageCode = code;
                copy.LanguageName = iso.Name;
            }

            return copy;
        }).ToList());
    }

    private static bool IsPgs(IMediaTrack track) =>
        SubtitleCodecExtensions.ParseSubtitleCodec(track.Codec) == SubtitleCodec.Pgs;

    private static TrackSnapshot Copy(TrackSnapshot track)
    {
        var copy = new TrackSnapshot();
        foreach (var property in typeof(TrackSnapshot).GetProperties()
                     .Where(p => p is { CanRead: true, CanWrite: true } && p.Name != nameof(TrackSnapshot.Snapshot)))
        {
            property.SetValue(copy, property.GetValue(track));
        }

        return copy;
    }

    // The file with other tracks: what the profile would plan if the file had them.
    private static MediaFile CopyWith(MediaFile file, List<TrackSnapshot> tracks)
    {
        return new MediaFile
        {
            Id = file.Id,
            ProfileId = file.ProfileId,
            Profile = file.Profile,
            Title = file.Title,
            OriginalLanguage = file.OriginalLanguage,
            Path = file.Path,
            Size = file.Size,
            OriginalTrackNames = file.OriginalTrackNames,
            Snapshot = new MediaSnapshot
            {
                ContainerType = file.Snapshot.ContainerType,
                Title = file.Snapshot.Title,
                Resolution = file.Snapshot.Resolution,
                DurationMs = file.Snapshot.DurationMs,
                VideoBitDepth = file.Snapshot.VideoBitDepth,
                TrackCount = tracks.Count,
                HasChapters = file.Snapshot.HasChapters,
                HasAttachments = file.Snapshot.HasAttachments,
                Chapters = file.Snapshot.Chapters,
                GlobalTags = file.Snapshot.GlobalTags,
                Tracks = tracks
            }
        };
    }

    // Runs the profile on the file with the SRT added. Null when the profile
    // would not keep it: adding it would only have the next run take it out.
    private static Candidate? PlaceByProfile(MediaFile file, ConversionPlan target, Profile profile,
        TrackSnapshot pgs, string language)
    {
        var srt = new TrackSnapshot
        {
            Index = file.Snapshot.Tracks.Max(t => t.Index) + 1,
            Type = MediaTrackType.Subtitles,
            Codec = nameof(SubtitleCodec.Srt),
            LanguageCode = language,
            LanguageName = pgs.LanguageName,
            Name = "",
            DurationMs = pgs.DurationMs
        };

        var withSrt = CopyWith(file, [..file.Snapshot.Tracks, srt]);

        var plan = withSrt.BuildTargetFromProfile(profile).Tracks;
        var position = plan.FindIndex(t => t.Index == srt.Index);
        if (position < 0)
        {
            return null;
        }

        var name = plan[position].Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = string.IsNullOrWhiteSpace(pgs.LanguageName) ? language : pgs.LanguageName;
        }

        var kept = target.Tracks.Select(t => t.Index).ToHashSet();
        var before = plan.Skip(position + 1).Select(t => t.Index).FirstOrDefault(kept.Contains, -1);
        return new Candidate(pgs.Index, language, name, before);
    }

    // Extracts the PGS track, reads every caption with Tesseract and writes the
    // SRT with the SDH text taken out. Null, with the reason logged, when there
    // is nothing worth adding.
    public static async Task<string?> MakeAsync(string mkv, Candidate candidate, string workFolder,
        Action<string> log, Action<double>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(workFolder);
        var sup = Path.Combine(workFolder, $"track{candidate.SourceIndex}.sup");
        var extract = await ToolRunner.RunAsync("mkvextract", [mkv, "tracks", $"{candidate.SourceIndex}:{sup}"],
            TimeSpan.FromHours(2), null, token);
        if (!extract.Success || !File.Exists(sup))
        {
            log($"Warning: no SRT for track {candidate.SourceIndex}: mkvextract failed ({extract.LastLine}).");
            return null;
        }

        var captions = PgsReader.Read(sup);
        if (captions.Count == 0)
        {
            log($"Warning: no SRT for track {candidate.SourceIndex}: it has no captions.");
            return null;
        }

        var language = SubtitleOcr.TesseractLanguage(candidate.LanguageCode);
        log($"Reading {captions.Count} captions of track {candidate.SourceIndex} with Tesseract ({language}).");
        var ocr = await SubtitleOcr.RecogniseAsync(captions, "tesseract", language,
            Path.Combine(workFolder, "ocr"), progress, token);

        var cues = Cues(ocr);
        if (cues.Count == 0)
        {
            log($"Warning: no SRT for track {candidate.SourceIndex}: Tesseract found no text.");
            return null;
        }

        var srt = Path.Combine(workFolder, $"track{candidate.SourceIndex}.srt");
        await File.WriteAllTextAsync(srt, Srt.Write(cues), token);
        log($"{SubtitleOcr.Describe(ocr)}; {cues.Count} cues in the SRT \"{candidate.Name}\".");
        return srt;
    }

    // The cleaned text of each caption; a caption that was only SDH ([door slams]) goes.
    public static List<SrtCue> Cues(IEnumerable<OcrCaption> ocr) =>
        ocr.Where(c => !string.IsNullOrWhiteSpace(c.Clean))
            .Select(c => new SrtCue(c.Start, c.End, c.Clean))
            .ToList();

    private static string Base(string? language) =>
        (language ?? "").Trim().ToLowerInvariant().Split('-')[0];
}

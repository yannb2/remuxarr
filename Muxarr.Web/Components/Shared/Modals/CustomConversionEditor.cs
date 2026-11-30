using System.Text.Json;
using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Core.MkvToolNix;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;

namespace Muxarr.Web.Components.Shared.Modals;

/// <summary>
/// What the custom conversion modal is actually doing: an editable copy of the
/// file's tracks, which of them to keep, and the order they go out in. It lives
/// outside the component so the rules (profile overlay, reordering, what reaches
/// the plan) can be exercised without a renderer.
/// </summary>
public class CustomConversionEditor
{
    private readonly MediaFile _file;
    private readonly List<TrackSnapshot> _tracks;
    private readonly HashSet<int> _selected = [];

    // Names follow whichever profile last wrote them: the one applied here, or
    // the file's own. Deliberately not the profile the page has selected, which
    // is a preview and may never touch this file.
    private Profile? _appliedProfile;

    // The table keeps the applied profile's order and default flags as tracks are edited (SDH
    // ticked, a language changed, a track ticked back in), so what is queued is what the next
    // profile run would write and no second remux is needed. Moving a track by hand ends that for
    // the order; setting Default by hand ends it for that type's default flags. Apply Profile
    // starts both again.
    private bool _orderFollowsProfile;
    private readonly HashSet<MediaTrackType> _defaultsSetByHand = [];

    // While the pointer is on the table, an edit does not move rows: the track the user just
    // flagged would slide away under the pointer and the next click would land on another track.
    // The types whose order is owed wait here and move when the pointer leaves (ReleaseOrder);
    // Build already queues them in the profile's order.
    private bool _holdingOrder;
    private readonly HashSet<MediaTrackType> _orderOwed = [];

    public CustomConversionEditor(MediaFile file)
    {
        _file = file;
        _tracks = file.Snapshot.Tracks.Select(t => t.ToSnapshot()).ToList();
        _tracks.AttachOriginalNames(file.OriginalTrackNames, file.Snapshot.Tracks);
        FileTitle = file.Snapshot.Title ?? "";
        Chapters = file.Snapshot.Chapters
            .Select(c => new ChapterEdit(c.StartMs, c.Title ?? "", c.Title ?? "")
            {
                Original = file.OriginalTrackNames?.OriginalChapterTitle(c.StartMs)
            })
            .ToList();
        Tags = BuildTags();

        // Start from raw file state: every track kept, no mutations applied.
        // ApplyProfile is how the user opts into a profile's rules.
        foreach (var track in _tracks)
        {
            _selected.Add(track.Index);
        }

        var present = _tracks
            .Where(t => t.Type != MediaTrackType.Video)
            .Select(t => t.LanguageName)
            .ToHashSet();

        Languages = IsoLanguage.Languages
            .OrderByDescending(l => present.Contains(l.Name))
            .ThenBy(l => l.Name)
            .ToList();

        MarkUnedited();
    }

    // What Build gave when the table was last filled, from the file or from a profile.
    private string? _unedited;

    /// <summary>Takes what the table shows now as the starting point that IsEdited compares with.</summary>
    public void MarkUnedited() => _unedited = Fingerprint();

    /// <summary>
    ///     The table differs from how it was filled: a track ticked or unticked, moved, renamed, a language or a
    ///     flag changed, or the title, chapters or tags edited. Add to Queue then queues what the table shows.
    /// </summary>
    public bool IsEdited => _unedited != null && Fingerprint() != _unedited;

    private string Fingerprint() => JsonSerializer.Serialize(Build());

    public IReadOnlyList<TrackSnapshot> Tracks => _tracks;

    /// <summary>
    /// The container title to write. Starts as the file's own; empty clears it.
    /// Only a change from the current title reaches the plan.
    /// </summary>
    public string FileTitle { get; set; } = "";

    public string CurrentFileTitle => _file.Snapshot.Title ?? "";

    /// <summary>One chapter's title as the file has it and as the user wants it.</summary>
    public sealed class ChapterEdit(long startMs, string current, string title)
    {
        public long StartMs { get; } = startMs;
        public string Current { get; } = current;
        public string Title { get; set; } = title;
        public bool IsChanged => !string.IsNullOrWhiteSpace(Title) && Title.Trim() != Current;

        /// <summary>The title from the track name backup, when the file arrived with one.</summary>
        public string? Original { get; init; }
    }

    /// <summary>True when the backup holds a chapter title that differs from the file's.</summary>
    public bool HasOriginalChapterTitles =>
        Chapters.Any(c => !string.IsNullOrEmpty(c.Original) && c.Original != c.Current);

    /// <summary>Puts back the titles the file arrived with, where the backup has one.</summary>
    public void UseOriginalChapterTitles()
    {
        foreach (var chapter in Chapters.Where(c => !string.IsNullOrEmpty(c.Original)))
        {
            chapter.Title = chapter.Original!;
        }
    }

    /// <summary>The file's chapters with editable titles. Only Matroska files can have them renamed.</summary>
    public List<ChapterEdit> Chapters { get; }

    public bool CanRenameChapters =>
        Chapters.Count > 0 && _file.Snapshot.ContainerType.ToContainerFamily() == ContainerFamily.Matroska;

    /// <summary>The file has chapters (listed or not), so they can be kept or removed.</summary>
    public bool HasChapters => _file.Snapshot.HasChapters || Chapters.Count > 0;

    /// <summary>
    /// Keep the chapters (true) or remove them all. Starts true; Apply Profile sets it from the
    /// profile's "Remove chapters". Removing wins over renaming.
    /// </summary>
    public bool KeepChapters { get; set; } = true;

    /// <summary>Titles every chapter "Chapter 1", "Chapter 2", ... with the given word.</summary>
    public void NumberChapters(string word = "Chapter")
    {
        var width = Chapters.Count >= 10 ? 2 : 1;
        for (var i = 0; i < Chapters.Count; i++)
        {
            Chapters[i].Title = $"{word} {(i + 1).ToString().PadLeft(width, '0')}";
        }
    }

    public void ResetChapters()
    {
        KeepChapters = true;
        foreach (var chapter in Chapters)
        {
            chapter.Title = chapter.Current;
        }
    }

    /// <summary>
    /// One global tag: as the file has it, as the user wants it, or one the user added. A slot is
    /// one of the usual tags (<see cref="DefaultTags"/>) the file does not have: listed so it can be
    /// filled, and left out of the file while it stays empty.
    /// </summary>
    public sealed class TagEdit(string name, string? current)
    {
        public string Name { get; set; } = name;
        public string? Current { get; } = current;
        public string Value { get; set; } = current ?? "";
        public bool Removed { get; set; }
        public bool IsNew => Current == null;
        public bool IsSlot { get; init; }

        /// <summary>What the tag holds, for the usual tags.</summary>
        public string? Hint { get; init; }

        public bool IsEmptySlot => IsSlot && string.IsNullOrWhiteSpace(Value);
        public bool IsChanged => !IsEmptySlot && (Removed || IsNew || Value != Current);
    }

    /// <summary>
    /// The global tags tag_release.py and Ripparr write, in that order: always listed on the editor,
    /// empty when the file does not have them, so any of them can be filled in.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, string Hint)> DefaultTags =
    [
        ("TMDB", "movie/603 or tv/1399"),
        ("IMDB", "tt0133093"),
        ("TVDB2", "series/121361"),
        ("RELEASE_NAME", "the scene name, ISO or disc name"),
        ("RELEASE_GROUP", "group of the release"),
        ("SOURCE_RELEASE_GROUP", "group of the ISO it was ripped from, Own disc"),
        ("DISC_TITLE", "title on the disc"),
        ("DISC_COUNTRY", "GBR, DEU, USA..."),
        ("SOURCE", "BDRemux, WEB-DL, DVDRemux..."),
        ("VIDEO_CODEC", "AVC, HEVC, AV1..."),
        ("HDR_FORMAT", "DV HDR10, HDR10+..."),
        ("DV_PROFILE", "7 FEL, 8.1..."),
        ("EDITION", "Director's Cut, Extended..."),
        ("LABEL", "release label: Criterion, Arrow..."),
        ("ORIGINAL_LANGUAGE", "English, French..."),
        ("ABSOLUTE_EPISODE", "absolute episode number (anime)"),
        ("QUALITY", "Radarr/Sonarr quality"),
        ("IMPORTED", "first import date"),
        ("RIPPED_WITH", "Ripparr version and playlist")
    ];

    // The usual tags first, in their order (with the file's value, or empty), then the file's
    // other tags in file order.
    private List<TagEdit> BuildTags()
    {
        var fileTags = _file.Snapshot.GlobalTags;
        var tags = new List<TagEdit>();
        foreach (var (name, hint) in DefaultTags)
        {
            var own = fileTags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            tags.Add(own == null
                ? new TagEdit(name, null) { IsSlot = true, Hint = hint }
                : new TagEdit(own.Name, own.Value) { Hint = hint });
        }

        tags.AddRange(fileTags
            .Where(t => !DefaultTags.Any(d => string.Equals(d.Name, t.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(t => new TagEdit(t.Name, t.Value)));
        return tags;
    }

    /// <summary>The file's global tags, editable. Only Matroska files can have them changed.</summary>
    public List<TagEdit> Tags { get; private set; }

    public bool CanEditTags => _file.Snapshot.ContainerType.ToContainerFamily() == ContainerFamily.Matroska;

    /// <summary>Matroska keeps an Original flag on each track; MP4 drops it on copy.</summary>
    public bool CanFlagOriginal => _file.Snapshot.ContainerType.ToContainerFamily() == ContainerFamily.Matroska;

    public bool TagsChanged => Tags.Any(t => t.IsChanged && !(t.IsNew && t.Removed));

    public void AddTag()
    {
        Tags.Add(new TagEdit("", null));
    }

    public void ResetTags()
    {
        Tags = BuildTags();
    }

    /// <summary>The tags the file has now.</summary>
    public int FileTagCount => _file.Snapshot.GlobalTags.Count;

    /// <summary>
    /// The global tag a release label (Criterion, Arrow...) is written to, as in Ripparr: the standard
    /// Matroska LABEL, "the imprint on the disc".
    /// </summary>
    public const string ReleaseLabelTag = "LABEL";

    /// <summary>Where the release label was kept before 1.1.2 (and Ripparr 0.4.33): read, and moved to LABEL on an edit.</summary>
    public const string OldReleaseLabelTag = "DISTRIBUTED_BY";

    /// <summary>
    /// The release label, kept in the LABEL global tag: typing fills the tag (adding it when the
    /// file has none), and an empty box removes it. A file tagged before 1.1.2 shows its
    /// DISTRIBUTED_BY value; any edit writes LABEL and removes DISTRIBUTED_BY.
    /// </summary>
    public string ReleaseLabel
    {
        get => (Tags.FirstOrDefault(t => !t.Removed && !t.IsEmptySlot && t.Name.Trim() == ReleaseLabelTag)
                ?? Tags.FirstOrDefault(t => !t.Removed && t.Name.Trim() == OldReleaseLabelTag))?.Value ?? "";
        set
        {
            var text = value.Trim();
            foreach (var old in Tags.Where(t => t.Name.Trim() == OldReleaseLabelTag).ToList())
            {
                if (old.IsNew)
                {
                    Tags.Remove(old);
                }
                else
                {
                    old.Removed = true;
                }
            }

            var tag = Tags.FirstOrDefault(t => t.Name.Trim() == ReleaseLabelTag);
            if (tag == null)
            {
                if (text.Length > 0)
                {
                    Tags.Add(new TagEdit(ReleaseLabelTag, null) { Value = text });
                }

                return;
            }

            if (text.Length == 0)
            {
                if (tag.IsSlot)
                {
                    tag.Value = "";
                }
                else if (tag.IsNew)
                {
                    Tags.Remove(tag);
                }
                else
                {
                    tag.Removed = true;
                }

                return;
            }

            tag.Removed = false;
            tag.Value = text;
        }
    }

    /// <summary>The tags in the track name backup, when they differ from the file's.</summary>
    public IReadOnlyList<FileTag>? BackedUpTags =>
        _file.OriginalTrackNames?.GlobalTags is { Count: > 0 } backup
        && !FileTag.SameSet(backup, _file.Snapshot.GlobalTags)
            ? backup
            : null;

    /// <summary>Makes the wanted tags the backed-up set: theirs back, the rest removed.</summary>
    public void UseBackedUpTags()
    {
        if (BackedUpTags is not { } backup)
        {
            return;
        }

        ResetTags();
        foreach (var tag in Tags)
        {
            var saved = backup.FirstOrDefault(b => b.Name == tag.Name);
            if (tag.IsSlot)
            {
                tag.Value = saved?.Value ?? "";
                continue;
            }

            tag.Removed = saved == null;
            tag.Value = saved?.Value ?? tag.Value;
        }

        foreach (var saved in backup.Where(b => Tags.All(t => t.Name != b.Name)))
        {
            Tags.Add(new TagEdit(saved.Name, null) { Value = saved.Value });
        }
    }

    /// <summary>Why the tags cannot be written as they are, or null when they can.</summary>
    public string? TagProblem
    {
        get
        {
            var kept = Tags.Where(t => !t.Removed && !t.IsEmptySlot).ToList();
            if (kept.Any(t => string.IsNullOrWhiteSpace(t.Name)))
            {
                return "Every tag needs a name.";
            }

            if (kept.FirstOrDefault(t => FileTag.IsContainerField(t.Name.Trim())) is { } reserved)
            {
                return $"\"{reserved.Name.Trim()}\" is a container field, not a tag.";
            }

            var duplicate = kept.GroupBy(t => t.Name.Trim()).FirstOrDefault(g => g.Count() > 1);
            return duplicate == null ? null : $"\"{duplicate.Key}\" is used twice.";
        }
    }

    public IReadOnlyList<IsoLanguage> Languages { get; }

    /// <summary>The name the track arrived with, when the backup has one that differs from the name now.</summary>
    public string? OriginalNameOf(TrackSnapshot track)
    {
        return string.IsNullOrWhiteSpace(track.OriginalName) || track.OriginalName == track.Name
            ? null
            : track.OriginalName;
    }

    /// <summary>Puts the original name back as the track's name, to edit from there.</summary>
    public void UseOriginalName(TrackSnapshot track)
    {
        if (OriginalNameOf(track) is { } original)
        {
            track.Name = original;
        }
    }

    /// <summary>
    /// The track's {description} under the profile's names, for the Description box. Null when the
    /// profile does not standardize this track type, or for video.
    /// </summary>
    public string? DescriptionOf(TrackSnapshot track)
    {
        return track.Type == MediaTrackType.Video ? null : track.DescriptionOf(_appliedProfile ?? _file.Profile);
    }

    /// <summary>Writes the profile's name for the track with this text as {description} ("=..." is the whole name).</summary>
    public void Describe(TrackSnapshot track, string? text)
    {
        track.DescribeTrack(_file, _appliedProfile ?? _file.Profile, _tracks, text);
    }

    public bool IsSelected(TrackSnapshot track)
    {
        return _selected.Contains(track.Index);
    }

    /// <summary>A conversion with no audio would produce an unplayable file.</summary>
    public bool HasAudio => _tracks.Any(t => t.Type == MediaTrackType.Audio && _selected.Contains(t.Index));

    public void ToggleTrack(TrackSnapshot track)
    {
        if (track.Type == MediaTrackType.Video)
        {
            return;
        }

        if (!_selected.Add(track.Index))
        {
            _selected.Remove(track.Index);
        }

        FollowProfile(track.Type);
    }

    /// <summary>
    /// Overlays a profile's target on the editable tracks: its selection, and any
    /// field it has an opinion on. Null fields mean "no opinion" and leave the
    /// track alone; "" on a name is an explicit clear.
    /// </summary>
    public void ApplyProfile(Profile profile)
    {
        var target = _file.BuildTargetFromProfile(profile);
        _appliedProfile = profile;

        var allowed = target.Tracks.Select(t => t.Index).ToHashSet();
        _selected.Clear();
        foreach (var track in _tracks.Where(t => allowed.Contains(t.Index)))
        {
            _selected.Add(track.Index);
        }

        foreach (var resolved in target.Tracks)
        {
            var editable = _tracks.FirstOrDefault(t => t.Index == resolved.Index);
            if (editable == null)
            {
                continue;
            }

            if (resolved.Name != null)
            {
                editable.Name = string.IsNullOrEmpty(resolved.Name) ? null : resolved.Name;
            }

            if (resolved.LanguageCode != null)
            {
                var iso = IsoLanguage.Find(resolved.LanguageCode);
                editable.LanguageCode = resolved.LanguageCode;
                editable.LanguageName = iso != IsoLanguage.Unknown ? iso.Name : editable.LanguageName;
            }

            if (resolved.IsDefault is { } isDefault)
            {
                editable.IsDefault = isDefault;
            }

            if (resolved.IsForced is { } isForced)
            {
                editable.IsForced = isForced;
            }

            if (resolved.IsCommentary is { } isComm)
            {
                editable.IsCommentary = isComm;
            }

            if (resolved.IsHearingImpaired is { } isHi)
            {
                editable.IsHearingImpaired = isHi;
            }

            if (resolved.IsVisualImpaired is { } isAd)
            {
                editable.IsVisualImpaired = isAd;
            }

            // The profile marks audio in the film's original language as Original
            // (null on containers that cannot keep it). Left out, a run from the
            // table wrote the file's old flag back and the file stayed flagged.
            if (resolved.IsOriginal is { } isOriginal)
            {
                editable.IsOriginal = isOriginal;
            }

            // Matroska strips IsDub during resolution and encodes it in the title;
            // read it back from whichever title applies so the UI stays consistent.
            editable.IsDub = resolved.IsDub ?? TrackNameFlags.ContainsDub(editable.Name);

            // Same for a language a container cannot tag: the resolver downgraded
            // the code and put the variant in the name, so read it back the way
            // the next scan will, or the dropdown contradicts the name beside it.
            editable.RefineLanguageFromName();
        }

        // The profile's file rules: "Remove chapters" and "Clear the file title".
        KeepChapters = target.HasChapters != false;
        if (target.Title == "")
        {
            FileTitle = "";
        }

        TakeProfileOrder(target);
        _orderFollowsProfile = true;
        _orderOwed.Clear();
        _defaultsSetByHand.Clear();
        MarkUnedited();
    }

    /// <summary>The table's order follows the applied profile: edits that change where a track goes move it.</summary>
    public bool OrderFollowsProfile => _orderFollowsProfile && _appliedProfile != null;

    /// <summary>A profile filled the table and then a track was moved by hand: the order no longer follows it.</summary>
    public bool OrderSetByHand => _appliedProfile != null && !_orderFollowsProfile;

    // After an edit: the kept tracks of this type take the profile's order again, in the rows kept
    // tracks of the type hold now, so an unticked track stays where it is on screen and a ticked one
    // joins the order. Then the profile's default flags, from the edited flags.
    private void FollowProfile(MediaTrackType type)
    {
        if (_appliedProfile is not { } profile || type == MediaTrackType.Video)
        {
            return;
        }

        if (_orderFollowsProfile)
        {
            if (_holdingOrder)
            {
                _orderOwed.Add(type);
            }
            else
            {
                OrderLikeProfile(_tracks, profile, type);
            }
        }

        var kept = _tracks.Where(t => _selected.Contains(t.Index)).ToList();
        foreach (var flagged in new[] { MediaTrackType.Audio, MediaTrackType.Subtitles })
        {
            if (!_defaultsSetByHand.Contains(flagged))
            {
                _file.ReassignDefaultFlags(profile, kept, flagged);
            }
        }
    }

    // The kept tracks of one type take the profile's order, in the rows kept tracks of the type
    // hold in the list now.
    private void OrderLikeProfile(List<TrackSnapshot> tracks, Profile profile, MediaTrackType type)
    {
        var rows = tracks
            .Select((t, i) => (Track: t, Row: i))
            .Where(x => x.Track.Type == type && _selected.Contains(x.Track.Index))
            .ToList();
        var ordered = _file.OrderLikeProfile(profile, rows.Select(x => x.Track).ToList());
        for (var i = 0; i < rows.Count; i++)
        {
            tracks[rows[i].Row] = ordered[i];
        }
    }

    /// <summary>
    /// The pointer is on the tracks table: edits keep every row where it is on screen, so a flagged
    /// track does not slide out from under the pointer. ReleaseOrder moves them.
    /// </summary>
    public void HoldOrder() => _holdingOrder = true;

    /// <summary>The pointer left the table: tracks an edit placed elsewhere move there now.</summary>
    public void ReleaseOrder()
    {
        _holdingOrder = false;
        if (_orderFollowsProfile && _appliedProfile is { } profile)
        {
            foreach (var type in _orderOwed)
            {
                OrderLikeProfile(_tracks, profile, type);
            }
        }

        _orderOwed.Clear();
    }

    /// <summary>An edit moved tracks of this type in the profile's order; the rows follow once the pointer leaves the table.</summary>
    public bool OrderOwed(MediaTrackType type) =>
        _orderFollowsProfile && _orderOwed.Contains(type)
                             && !InPlanOrder().Where(t => t.Type == type).SequenceEqual(_tracks.Where(t => t.Type == type));

    // The tracks in the order they go out: the table's, plus any move still owed while the pointer is on it.
    private List<TrackSnapshot> InPlanOrder()
    {
        if (!_orderFollowsProfile || _orderOwed.Count == 0 || _appliedProfile is not { } profile)
        {
            return _tracks;
        }

        var tracks = _tracks.ToList();
        foreach (var type in _orderOwed)
        {
            OrderLikeProfile(tracks, profile, type);
        }

        return tracks;
    }

    // The profile's track order (language priority, custom rules...) for the tracks it
    // keeps; within each type the ones it drops follow, in file order, so they stay
    // under their own heading.
    private void TakeProfileOrder(ConversionPlan target)
    {
        var rank = target.Tracks.Select((t, i) => (t.Index, i)).ToDictionary(x => x.Index, x => x.i);
        var types = target.Tracks.Where(t => t.Type != MediaTrackType.Video).Select(t => t.Type)
            .Concat(_tracks.Where(t => t.Type != MediaTrackType.Video).Select(t => t.Type))
            .Distinct()
            .ToList();

        var ordered = _tracks.Where(t => t.Type == MediaTrackType.Video).ToList();
        foreach (var type in types)
        {
            var ofType = _tracks.Where(t => t.Type == type).ToList();
            ordered.AddRange(ofType.Where(t => _selected.Contains(t.Index)).OrderBy(t => rank.GetValueOrDefault(t.Index, int.MaxValue)));
            ordered.AddRange(ofType.Where(t => !_selected.Contains(t.Index)));
        }

        _tracks.Clear();
        _tracks.AddRange(ordered);
    }

    /// <summary>
    /// Every metadata edit goes through here, so the track name follows whatever
    /// changed. The user sees the title that will actually be written, and the
    /// profile has nothing left to rename behind the conversion.
    /// </summary>
    public void Edit(TrackSnapshot track, Action<TrackSnapshot> edit)
    {
        var before = Placing(track);
        var wasDefault = track.IsDefault;

        track.ApplyTrackEdit(_file, _appliedProfile ?? _file.Profile, _tracks, edit);

        if (track.IsDefault != wasDefault)
        {
            // Default set by hand: the profile stops choosing this type's default track.
            _defaultsSetByHand.Add(track.Type);
        }

        if (Placing(track) != before && _selected.Contains(track.Index))
        {
            FollowProfile(track.Type);
        }
    }

    // What decides where the profile puts a track and which track it makes default.
    private static (string?, bool, bool, bool, bool, bool, bool) Placing(TrackSnapshot t) =>
        (t.LanguageName, t.IsForced, t.IsHearingImpaired, t.IsCommentary, t.IsVisualImpaired, t.IsDub, t.IsOriginal);

    /// <summary>Flags set from a track check ("Use these flags", "Commentary or AD?"), or before the modal opens.</summary>
    public void ApplyPresets(IReadOnlyDictionary<int, TrackFlagPreset>? presets)
    {
        if (presets == null)
        {
            return;
        }

        foreach (var (index, preset) in presets)
        {
            if (_tracks.FirstOrDefault(t => t.Index == index) is not { } track)
            {
                continue;
            }

            Edit(track, t =>
            {
                t.IsHearingImpaired = preset.HearingImpaired ?? t.IsHearingImpaired;
                t.IsCommentary = preset.Commentary ?? t.IsCommentary;
                t.IsVisualImpaired = preset.VisualImpaired ?? t.IsVisualImpaired;
                t.IsForced = preset.Forced ?? t.IsForced;
            });
        }
    }

    public void SetLanguage(TrackSnapshot track, string? languageName)
    {
        if (string.IsNullOrEmpty(languageName))
        {
            return;
        }

        var iso = IsoLanguage.Find(languageName);

        // A video track's name says nothing about its language, so none of the
        // name markers audio and subtitles get apply.
        if (track.Type == MediaTrackType.Video)
        {
            track.LanguageName = iso.Name;
            track.LanguageCode = iso.WriteCode ?? track.LanguageCode;
            return;
        }

        Edit(track, t =>
        {
            t.LanguageName = iso.Name;
            t.LanguageCode = iso.WriteCode ?? t.LanguageCode;
        });
    }

    public bool CanMoveUp(TrackSnapshot track)
    {
        var index = _tracks.IndexOf(track);
        return index > 0 && _tracks[index - 1].Type != MediaTrackType.Video;
    }

    public bool CanMoveDown(TrackSnapshot track)
    {
        var index = _tracks.IndexOf(track);
        return index >= 0 && index < _tracks.Count - 1;
    }

    public void Move(TrackSnapshot track, int direction)
    {
        var index = _tracks.IndexOf(track);
        var newIndex = index + direction;
        if (index < 0 || newIndex < 0 || newIndex >= _tracks.Count)
        {
            return;
        }

        _tracks.RemoveAt(index);
        _tracks.Insert(newIndex, track);

        // The order is the user's from here on, until a profile is applied again: the one on
        // screen, so a move an edit still owed is dropped.
        _orderFollowsProfile = false;
        _orderOwed.Clear();
    }

    /// <summary>
    /// The plan for what is on screen. Video always survives; everything else in
    /// display order (with any move an edit still owes while the pointer is on the
    /// table already made), which is what the converter writes and what the planner
    /// compares against the source to decide a remux is needed.
    /// </summary>
    /// <summary>
    /// What the conversion also writes when it runs, worked out as the converter does from what Build gives:
    /// DV_PROFILE, HDR_FORMAT and VIDEO_CODEC from the video track, the title's edition from EDITION (each
    /// unless edited here), and what looks wrong in the title. Not part of the plan, so it does not count as an
    /// edit; the converter works it out again from a fresh scan.
    /// </summary>
    public FollowedTags.Result FollowUpdates
    {
        get
        {
            var plan = Build();
            return FollowedTags.Plan(_file.Snapshot, _file.Path, plan.GlobalTags, plan.Title);
        }
    }

    public ConversionPlan Build()
    {
        var tracks = InPlanOrder();
        var video = tracks.Where(t => t.Type == MediaTrackType.Video);
        var kept = tracks.Where(t => t.Type != MediaTrackType.Video && _selected.Contains(t.Index));
        var plan = _file.BuildTargetFromCustom(video.Concat(kept).ToList());

        var title = FileTitle.Trim();
        if (title != CurrentFileTitle)
        {
            plan.Title = title;
        }

        if (!KeepChapters && HasChapters)
        {
            plan.HasChapters = false;
        }
        else if (CanRenameChapters && Chapters.Any(c => c.IsChanged))
        {
            plan.Chapters = Chapters
                .Select(c => new ChapterInfo { StartMs = c.StartMs, Title = c.IsChanged ? c.Title.Trim() : null })
                .ToList();
        }

        if (CanEditTags && TagsChanged && TagProblem == null)
        {
            plan.GlobalTags = Tags
                .Where(t => !t.Removed && !t.IsEmptySlot)
                .Select(t => new FileTag { Name = t.Name.Trim(), Value = t.Value })
                .ToList();
        }

        return plan;
    }
}

/// <summary>Flags to set on one track when the custom conversion opens; null leaves a flag as it is.</summary>
public sealed record TrackFlagPreset(bool? HearingImpaired = null, bool? Commentary = null, bool? VisualImpaired = null, bool? Forced = null);

using Muxarr.Core.Models;

namespace Muxarr.Data.Extensions;

/// <summary>
/// One thing the file's profile would still change in its metadata, and why: what makes the dashboard count the
/// file under Metadata issues. TrackIndex is the track's (null for the file title or an order issue); Type is set
/// for a track or a track type's order.
/// </summary>
public sealed record MetadataIssue(int? TrackIndex, MediaTrackType? Type, string What, string Detail)
{
    public override string ToString() => $"{What}: {Detail}";
}

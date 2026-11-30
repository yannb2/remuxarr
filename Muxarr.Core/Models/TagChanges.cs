namespace Muxarr.Core.Models;

/// <summary>How one global tag differs between two states of a file.</summary>
public enum TagChange
{
    Same,
    Added,
    Changed,
    Removed
}

/// <summary>One global tag before and after a conversion: null on the side that does not have it.</summary>
public sealed record TagRow(string Name, string? Before, string? After, TagChange Change);

/// <summary>Lines up a file's global tags before and after a conversion, for the Conversion details page.</summary>
public static class TagChanges
{
    /// <summary>
    /// Every tag of either side, matched by name whatever the case: the old tags in their order (removed ones
    /// included), then the new ones in theirs.
    /// </summary>
    public static List<TagRow> Compare(IReadOnlyList<FileTag> before, IReadOnlyList<FileTag> after)
    {
        var rows = new List<TagRow>();
        var used = new HashSet<int>();
        foreach (var old in before)
        {
            var index = -1;
            for (var i = 0; i < after.Count; i++)
            {
                if (!used.Contains(i) && string.Equals(after[i].Name, old.Name, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                rows.Add(new TagRow(old.Name, old.Value, null, TagChange.Removed));
                continue;
            }

            used.Add(index);
            var value = after[index].Value;
            rows.Add(new TagRow(after[index].Name, old.Value, value,
                value == old.Value ? TagChange.Same : TagChange.Changed));
        }

        for (var i = 0; i < after.Count; i++)
        {
            if (!used.Contains(i))
            {
                rows.Add(new TagRow(after[i].Name, null, after[i].Value, TagChange.Added));
            }
        }

        return rows;
    }
}

namespace Muxarr.Core.Utilities;

/// <summary>
///     A library category is the folder right under a library root that holds title folders,
///     e.g. <c>/movies/anime/Title (2026)/Title (2026).mkv</c> is in "anime" when <c>/movies</c>
///     is a profile directory. A file sitting directly in its title folder under the root
///     (<c>/movies/Title (2026)/Title (2026).mkv</c>) has no category.
/// </summary>
public static class LibraryCategory
{
    // Known categories come first, in this order; any other folder name follows A to Z.
    private static readonly string[] KnownOrder = ["live-action", "anime", "animated", "other"];

    /// <summary>
    ///     The outermost library roots: trailing separators trimmed, duplicates and roots
    ///     inside another root dropped, so /movies/anime under /movies counts as a category.
    /// </summary>
    public static List<string> TopRoots(IEnumerable<string> directories)
    {
        var roots = directories
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim().TrimEnd('/', '\\'))
            .Where(d => d.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(d => d.Length)
            .ToList();

        var top = new List<string>();
        foreach (var root in roots)
        {
            if (!top.Any(t => IsUnder(root, t)))
            {
                top.Add(root);
            }
        }

        return top;
    }

    /// <summary>The category folder of a file, or null when it has none.</summary>
    public static string? Of(string path, IReadOnlyList<string> roots)
    {
        foreach (var root in roots)
        {
            if (!IsUnder(path, root))
            {
                continue;
            }

            var rest = path[(root.Length + 1)..];
            var parts = rest.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

            // category / title folder / ... / file
            return parts.Length >= 3 ? parts[0] : null;
        }

        return null;
    }

    /// <summary>Path prefixes (with the trailing separator) that select one category.</summary>
    public static List<string> Prefixes(string category, IReadOnlyList<string> roots)
    {
        return roots.Select(r => r + Separator(r) + category + Separator(r)).ToList();
    }

    /// <summary>Known categories first (live-action, anime, animated, other), then A to Z.</summary>
    public static IEnumerable<T> Order<T>(IEnumerable<T> items, Func<T, string> name)
    {
        return items
            .OrderBy(i => Rank(name(i)))
            .ThenBy(i => name(i), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>"live-action" becomes "Live-action" for the dropdown.</summary>
    public static string Display(string category)
    {
        return category.Length == 0 ? category : char.ToUpperInvariant(category[0]) + category[1..];
    }

    private static int Rank(string category)
    {
        var index = Array.FindIndex(KnownOrder, k => string.Equals(k, category, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? KnownOrder.Length : index;
    }

    private static bool IsUnder(string path, string root)
    {
        return path.Length > root.Length + 1 &&
               path.StartsWith(root, StringComparison.Ordinal) &&
               path[root.Length] is '/' or '\\';
    }

    private static string Separator(string root)
    {
        return root.Contains('\\') && !root.Contains('/') ? "\\" : "/";
    }
}

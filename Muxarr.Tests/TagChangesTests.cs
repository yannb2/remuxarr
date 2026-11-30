using Muxarr.Core.Models;

namespace Muxarr.Tests;

/// <summary>The Tags Before / Tags After cards on the Conversion details page.</summary>
[TestClass]
public class TagChangesTests
{
    private static List<FileTag> Tags(params (string Name, string Value)[] tags)
    {
        return tags.Select(t => new FileTag { Name = t.Name, Value = t.Value }).ToList();
    }

    [TestMethod]
    public void Compare_SaysWhatTheConversionAddedChangedAndRemoved()
    {
        var before = Tags(("TMDB", "movie/803796"), ("HDR_FORMAT", "DV HDR10"), ("DISTRIBUTED_BY", "Arrow"), ("DV_PROFILE", "7"));
        var after = Tags(("TMDB", "movie/803796"), ("HDR_FORMAT", "DV HDR10"), ("dv_profile", "7 MEL"), ("LABEL", "Arrow"));

        var rows = TagChanges.Compare(before, after);

        CollectionAssert.AreEqual(
            new[] { "TMDB Same", "HDR_FORMAT Same", "DISTRIBUTED_BY Removed", "dv_profile Changed", "LABEL Added" },
            rows.Select(r => $"{r.Name} {r.Change}").ToArray(), "old order first, added at the end, matched whatever the case");
        var dv = rows.Single(r => r.Change == TagChange.Changed);
        Assert.AreEqual("7", dv.Before);
        Assert.AreEqual("7 MEL", dv.After);
        Assert.IsNull(rows.Single(r => r.Change == TagChange.Removed).After);
        Assert.IsNull(rows.Single(r => r.Change == TagChange.Added).Before);
    }

    [TestMethod]
    public void Compare_NothingChanged()
    {
        var tags = Tags(("TMDB", "movie/603"));

        Assert.IsTrue(TagChanges.Compare(tags, Tags(("TMDB", "movie/603"))).All(r => r.Change == TagChange.Same));
        Assert.AreEqual(0, TagChanges.Compare([], []).Count);
    }
}

using Microsoft.EntityFrameworkCore;
using Muxarr.Core.Utilities;
using Muxarr.Data;
using Muxarr.Data.Entities;
using Muxarr.Data.Extensions;

namespace Muxarr.Tests;

[TestClass]
public class LibraryCategoryTests
{
    private static readonly List<string> Roots = LibraryCategory.TopRoots(["/movies/", "/tv", "/movies/anime"]);

    [TestMethod]
    public void TopRoots_DropsNestedAndTrailingSlash()
    {
        CollectionAssert.AreEqual(new[] { "/tv", "/movies" }, Roots);
    }

    [TestMethod]
    [DataRow("/movies/live-action/Heat (1995)/Heat (1995).mkv", "live-action")]
    [DataRow("/movies/anime/Akira (1988)/Akira (1988).mkv", "anime")]
    [DataRow("/movies/animated/Up (2009)/Featurettes/Making of.mkv", "animated")]
    [DataRow("/tv/anime/Frieren (2023)/Season 01/Frieren S01E01.mkv", "anime")]
    [DataRow("/tv/other/Show (2020)/Season 01/Show S01E01.mkv", "other")]
    [DataRow("/movies/Heat (1995)/Heat (1995).mkv", null)]
    [DataRow("/movies/Heat.mkv", null)]
    [DataRow("/moviesx/anime/Akira (1988)/Akira.mkv", null)]
    [DataRow("/downloads/anime/Akira (1988)/Akira.mkv", null)]
    public void Of_IsTheFolderUnderTheRoot(string path, string? expected)
    {
        Assert.AreEqual(expected, LibraryCategory.Of(path, Roots));
    }

    [TestMethod]
    public void Order_KnownFirstThenAToZ()
    {
        var ordered = LibraryCategory.Order(new[] { "zzz", "other", "animated", "Docs", "anime", "live-action" }, x => x);
        CollectionAssert.AreEqual(new[] { "live-action", "anime", "animated", "other", "Docs", "zzz" },
            ordered.ToList());
    }

    [TestMethod]
    public void Display_CapitalisesFirstLetter()
    {
        Assert.AreEqual("Live-action", LibraryCategory.Display("live-action"));
    }

    [TestMethod]
    public async Task WhereCategory_FiltersInSql()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"muxarr_cat_test_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        try
        {
            await using (var context = new AppDbContext(options))
            {
                await context.Database.EnsureCreatedAsync();
                var profile = new Profile { Name = "Test" };
                foreach (var path in new[]
                         {
                             "/movies/anime/Akira (1988)/Akira (1988).mkv",
                             "/movies/animated/Up (2009)/Up (2009).mkv",
                             "/tv/anime/Frieren (2023)/Season 01/Frieren S01E01.mkv",
                             "/tv/live-action/anime (2020)/Season 01/anime S01E01.mkv",
                             "/movies/live-action/Heat (1995)/Heat (1995).mkv"
                         })
                {
                    context.MediaFiles.Add(new MediaFile { Path = path, Profile = profile });
                }

                await context.SaveChangesAsync();
            }

            await using (var context = new AppDbContext(options))
            {
                var anime = await context.MediaFiles.WhereCategory("anime", Roots)
                    .Select(f => f.Path).OrderBy(p => p).ToListAsync();
                CollectionAssert.AreEqual(new[]
                {
                    "/movies/anime/Akira (1988)/Akira (1988).mkv",
                    "/tv/anime/Frieren (2023)/Season 01/Frieren S01E01.mkv"
                }, anime);

                Assert.AreEqual(5, await context.MediaFiles.WhereCategory("", Roots).CountAsync());
                Assert.AreEqual(0, await context.MediaFiles.WhereCategory("anime", []).CountAsync());
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }
}

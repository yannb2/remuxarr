using Muxarr.Core.Config;

namespace Muxarr.Tests;

// Yann 2026-12-01: Remux a file could not reach /movies/TO-CHECK, a plain folder Radarr does not
// know. The page now lists the library's top folders on its own, next to the folders outside it.
[TestClass]
public class RemuxFileFoldersTests
{
    [TestMethod]
    public void LibraryTopFoldersComeFirst_ThenTheOutsideFolders()
    {
        var config = new ProcessingConfig();

        var folders = config.GetRemuxFileFolders(["/movies/live-action", "/movies/anime", "/tv/live-action"]);

        CollectionAssert.AreEqual(new[] { "/movies", "/tv", "/downloads", "/mnt/pc" }, folders);
    }

    [TestMethod]
    public void AFolderInsideAnotherListedOneIsLeftOut()
    {
        var config = new ProcessingConfig { DonorFolders = "/downloads\n/downloads/import\n/movies/TO-CHECK" };

        var folders = config.GetRemuxFileFolders(["/movies"]);

        CollectionAssert.AreEqual(new[] { "/movies", "/downloads" }, folders);
    }

    [TestMethod]
    public void NoProfiles_OnlyTheOutsideFolders()
    {
        var folders = new ProcessingConfig().GetRemuxFileFolders(["", "relative/path"]);

        CollectionAssert.AreEqual(new[] { "/downloads", "/mnt/pc" }, folders);
    }
}

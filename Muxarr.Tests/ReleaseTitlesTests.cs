using Muxarr.Core.Utilities;

namespace Muxarr.Tests;

[TestClass]
public class ReleaseTitlesTests
{
    [TestMethod]
    public void RipparrImportName_GetsTheCountryAndKeepsItsWords()
    {
        var name = ReleaseTitles.WithCountry(
            "/downloads/ripparr/Heat (1995) [2160p][HEVC][BD Remux][DV HDR10][TrueHD Atmos 7.1]-YBRIP.mkv",
            "Heat (1995) [2160p][HEVC][BDRemux][DV HDR10][TrueHD Atmos 7.1]-YBRIP.mkv", "GBR");

        Assert.AreEqual("Heat.1995.2160p.HEVC.BD.Remux.DV.HDR10.TrueHD.Atmos.7.1.YBRIP.GBR-NAMEFIX", name);
    }

    [TestMethod]
    public void SceneName_KeepsItsGroupBeforeTheMarker()
    {
        var name = ReleaseTitles.WithCountry("Heat.1995.2160p.UHD.BluRay.REMUX.HEVC.DV.TrueHD.7.1-FraMeSToR",
            "Heat (1995) [2160p][HEVC][BDRemux][DV HDR10][TrueHD 7.1]-FraMeSToR.mkv", "DEU");

        Assert.AreEqual("Heat.1995.2160p.UHD.BluRay.REMUX.HEVC.DV.TrueHD.7.1.DEU-FraMeSToR-NAMEFIX", name);
    }

    [TestMethod]
    public void NameWithoutCodec_TakesTheFileNamesCodec()
    {
        // A -NAMEFIX name without a codec word would lose the file's [AVC] (create_rename_cfs.py codec formats).
        var name = ReleaseTitles.WithCountry("Quantum.Leap.S01E04.1080p.BluRay.REMUX.DTS-HD.MA.2.0-GROUP",
            "Quantum Leap (1989) - S01E04 - Double Identity [1080p][AVC][BDRemux][DTS-HD MA 2.0]-GROUP.mkv", "GBR");

        Assert.AreEqual("Quantum.Leap.S01E04.1080p.AVC.BluRay.REMUX.DTS-HD.MA.2.0.GBR-GROUP-NAMEFIX", name);
    }

    [TestMethod]
    public void EarlierNamefix_IsNotMarkedTwice_AndAnOtherCountryGoes()
    {
        var name = ReleaseTitles.WithCountry("Heat.1995.2160p.HEVC.BluRay.REMUX.GBR-GRP-NAMEFIX",
            "Heat (1995) [2160p][HEVC][BDRemux][GBR]-GRP.mkv", "DEU");

        Assert.AreEqual("Heat.1995.2160p.HEVC.BluRay.REMUX.DEU-GRP-NAMEFIX", name);
    }

    [TestMethod]
    public void CountryAlreadyThere_OnlyGetsTheMarker()
    {
        var name = ReleaseTitles.WithCountry("Heat.1995.GER.2160p.UHD.BluRay.HEVC-GRP", "Heat (1995).mkv", "DEU");

        Assert.AreEqual("Heat.1995.GER.2160p.UHD.BluRay.HEVC-GRP-NAMEFIX", name);
    }

    [TestMethod]
    public void TitleWordsBeforeTheResolution_AreLeftAlone()
    {
        var name = ReleaseTitles.WithCountry("Team America World Police USA 2004 1080p BluRay x264-GRP.mkv",
            "Team America (2004) [1080p][AVC][BDRip]-GRP.mkv", "GBR");

        Assert.AreEqual("Team.America.World.Police.USA.2004.1080p.BluRay.x264.GBR-GRP-NAMEFIX", name);
    }
}

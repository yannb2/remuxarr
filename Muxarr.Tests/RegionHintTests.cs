using Arrkit.Subtitles;
using Muxarr.Core.Language;
using Muxarr.Core.Extensions;
using Muxarr.Web.Components.Shared.Modals;
using Muxarr.Web.Components.Shared.TrackChecks;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>The subtitle check's region hint: which language its button sets.</summary>
[TestClass]
public class RegionHintTests
{
    [TestMethod]
    [DataRow("CA", "French (Canada)")]
    [DataRow("FR", "French (France)")]
    [DataRow("US", "English (US)")]
    [DataRow("GB", "English (UK)")]
    public void LanguageFor_IsALanguageThisAppKnows(string region, string expected)
    {
        var name = TrackCheckSession.LanguageFor(new RegionGuess(region, "", []));
        Assert.AreEqual(expected, name);
        Assert.AreEqual(expected, IsoLanguage.Find(name).Name, "the button sets a language the dropdown has");
    }

    [TestMethod]
    public void SetFromTheHint_ChangesTheTracksLanguage()
    {
        var file = MakeFile("English", Video(0), Sub(1, "French", codec: nameof(SubtitleCodec.Pgs)));
        file.Snapshot.ContainerType = "Matroska";
        var editor = new CustomConversionEditor(file);
        var track = editor.Tracks.First(t => t.Index == 1);

        editor.SetLanguage(track, TrackCheckSession.LanguageFor(new RegionGuess("CA", "Québec French", ["courriel"])));

        Assert.AreEqual("French (Canada)", track.LanguageName);
        Assert.AreEqual("fr-CA", editor.Build().Tracks.First(t => t.Index == 1).LanguageCode);
    }
}

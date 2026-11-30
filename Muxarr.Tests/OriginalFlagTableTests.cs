using Muxarr.Core.Extensions;
using Muxarr.Core.Language;
using Muxarr.Core.Models;
using Muxarr.Data.Entities;
using Muxarr.Web.Components.Shared.Modals;
using static Muxarr.Tests.TestData;

namespace Muxarr.Tests;

/// <summary>
/// A run from the table (Add to Queue once it is edited) writes the Original flag the
/// profile wants, not the file's old one.
/// </summary>
[TestClass]
public class OriginalFlagTableTests
{
    private static MediaFile MkvFile(string originalLanguage, params TrackSnapshot[] tracks)
    {
        var file = MakeFile(originalLanguage, tracks);
        file.Snapshot.ContainerType = "Matroska";
        return file;
    }

    private static Profile EnglishAndGerman() => MakeProfile(audio: new TrackSettings
    {
        Enabled = true,
        AllowedLanguages = [IsoLanguage.Find("English"), IsoLanguage.Find("German")]
    });

    [TestMethod]
    public void ApplyProfile_TakesTheProfilesOriginalFlag()
    {
        var profile = EnglishAndGerman();
        var file = MkvFile("English", Video(0),
            Audio(1, "English", isOriginal: false),
            Audio(2, "German", isOriginal: true));
        file.Profile = profile;
        var editor = new CustomConversionEditor(file);

        editor.ApplyProfile(profile);

        Assert.IsTrue(editor.Tracks.First(t => t.Index == 1).IsOriginal, "English audio of an English film is original");
        Assert.IsFalse(editor.Tracks.First(t => t.Index == 2).IsOriginal, "German audio loses the flag");

        var plan = editor.Build();
        Assert.AreEqual(true, plan.Tracks.First(t => t.Index == 1).IsOriginal);
        Assert.AreEqual(false, plan.Tracks.First(t => t.Index == 2).IsOriginal);
    }

    [TestMethod]
    public void ApplyProfile_ThenAnEdit_StillWritesTheFlag()
    {
        var profile = EnglishAndGerman();
        var file = MkvFile("English", Video(0),
            Audio(1, "English", isOriginal: false),
            Audio(2, "German"));
        file.Profile = profile;
        var editor = new CustomConversionEditor(file);
        editor.ApplyProfile(profile);

        var german = editor.Tracks.First(t => t.Index == 2);
        editor.Edit(german, t => t.IsCommentary = true);

        Assert.AreEqual(true, editor.Build().Tracks.First(t => t.Index == 1).IsOriginal);
    }

    [TestMethod]
    public void LanguageChange_MovesTheFlag()
    {
        var file = MkvFile("English", Video(0),
            Audio(1, "German", isOriginal: false),
            Audio(2, "English", isOriginal: true));
        var editor = new CustomConversionEditor(file);

        editor.SetLanguage(editor.Tracks.First(t => t.Index == 1), "English");
        editor.SetLanguage(editor.Tracks.First(t => t.Index == 2), "German");

        Assert.IsTrue(editor.Tracks.First(t => t.Index == 1).IsOriginal);
        Assert.IsFalse(editor.Tracks.First(t => t.Index == 2).IsOriginal);
    }

    [TestMethod]
    public void OriginalToggle_OnlyOnMatroska()
    {
        Assert.IsTrue(new CustomConversionEditor(MkvFile("English", Video(0), Audio(1))).CanFlagOriginal);

        var mp4 = MakeFile("English", Video(0), Audio(1));
        mp4.Snapshot.ContainerType = "MP4/QuickTime";
        Assert.IsFalse(new CustomConversionEditor(mp4).CanFlagOriginal);
    }
}

using Arrkit.Subtitles;
using Muxarr.Web.Components.Shared.TrackChecks;

namespace Muxarr.Tests;

/// <summary>"Read every caption" after a whole-track check: the marks, the kind buttons and the search.</summary>
[TestClass]
public class EveryCaptionTests
{
    private static List<ReadCaption> Read(string language, params (string Text, bool Forced)[] lines) =>
        TrackCheckSession.Marked(
            lines.Select((l, i) => new OcrCaption(i, TimeSpan.FromSeconds(i * 4), TimeSpan.FromSeconds(i * 4 + 2), l.Forced, l.Text, l.Text)).ToList(),
            language);

    [TestMethod]
    public void Marked_NumbersFromOneAndMarksEachLine()
    {
        var all = Read("fre", ("Où vas-tu ?", false), ("[Porte qui claque]", false), ("Envoie-moi un courriel.", false));

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, all.Select(c => c.Number).ToArray());
        Assert.AreEqual(0, all[0].Marks.Count);
        Assert.IsTrue(all[1].Has("sdh"));
        Assert.AreEqual("Québec: courriel", all[2].Marks.Single(m => m.Kind == "CA").Label);
    }

    [TestMethod]
    public void KindCounts_OnlyKindsTheTrackHas_InTheFixedOrder()
    {
        var all = Read("eng", ("What colour?", false), ("[door slams]", false), ("Ask your mum.", false), ("Hi.", true));

        var kinds = TrackCheckSession.KindCounts(all);

        CollectionAssert.AreEqual(new[] { "sdh", "GB", "forced" }, kinds.Select(k => k.Kind).ToArray());
        Assert.AreEqual(2, kinds.Single(k => k.Kind == "GB").Count);
    }

    [TestMethod]
    public void Filter_ByKindAndText_IgnoresCaseAndAccents()
    {
        var all = Read("fre", ("Bienvenue au Québec.", false), ("On part ce week-end.", false), ("[Musique]", false));

        Assert.AreEqual(3, TrackCheckSession.Filter(all, "", "").Count);
        Assert.AreEqual("On part ce week-end.", TrackCheckSession.Filter(all, "FR", null).Single().Caption.Text);
        Assert.AreEqual(1, TrackCheckSession.Filter(all, "", "QUEBEC").Single().Number);
        Assert.AreEqual(0, TrackCheckSession.Filter(all, "sdh", "quebec").Count);
    }

    [TestMethod]
    public void ClosingTheResults_ForgetsEveryCaption()
    {
        var state = new TrackCheckState { AllCaptions = Read("eng", ("Hello.", false)), ShowAll = true, AllKind = "sdh" };
        state.OpenPictures.Add(1);

        state.Close();

        Assert.IsNull(state.AllCaptions);
        Assert.IsFalse(state.ShowAll);
        Assert.AreEqual("", state.AllKind);
        Assert.AreEqual(0, state.OpenPictures.Count);
    }
}

using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Views;

[TestClass]
public class PinnedHeaderResolverTests
{
    private const double Pin = 90;

    private static PinCandidate C(double top, bool pinnable) => new(top, pinnable);

    private static PinPlacement? Resolve(params PinCandidate[] items) => PinnedHeaderResolver.Resolve(items, Pin);

    [TestMethod]
    public void Resolve_EmptyList_ReturnsNull() => Assert.IsNull(Resolve());

    [TestMethod]
    public void Resolve_AllBelowViewportTop_ReturnsNull() => Assert.IsNull(Resolve(C(200, true), C(500, true)));

    [TestMethod]
    public void Resolve_TopmostItemScrolledPast_PinsIt()
    {
        var p = Resolve(C(-300, true), C(200, true));
        Assert.AreEqual(0, p!.Value.Index);
        Assert.AreEqual(0, p.Value.OffsetY);
    }

    [TestMethod]
    public void Resolve_PinsLastItemAtOrAboveTop() =>
        Assert.AreEqual(1, Resolve(C(-500, true), C(-100, true), C(300, true))!.Value.Index);

    [TestMethod]
    public void Resolve_ItemWithinEpsilon_CountsAsPassed() =>
        Assert.AreEqual(0, Resolve(C(0.3, true))!.Value.Index);

    [TestMethod]
    public void Resolve_SectionHeadingTopmost_KeepsLastRealItem() =>
        Assert.AreEqual(0, Resolve(C(-500, true), C(-100, false), C(300, true))!.Value.Index);

    [TestMethod]
    public void Resolve_OnlySectionAbove_ReturnsNull() => Assert.IsNull(Resolve(C(-100, false), C(300, true)));

    [TestMethod]
    public void Resolve_NextItemApproaching_PushesPinUp()
    {
        var p = Resolve(C(-500, true), C(30, true));
        Assert.AreEqual(0, p!.Value.Index);
        Assert.AreEqual(-60, p.Value.OffsetY, 0.001);
    }

    [TestMethod]
    public void Resolve_NextItemFarAway_NoPush() =>
        Assert.AreEqual(0, Resolve(C(-500, true), C(200, true))!.Value.OffsetY);

    [TestMethod]
    public void Resolve_NextPinnableBehindSection_StillPushes()
    {
        // the section at 10 does not push; the next pinnable item at 40 does
        var p = Resolve(C(-500, true), C(10, false), C(40, true));
        Assert.AreEqual(0, p!.Value.Index);
        Assert.AreEqual(-50, p.Value.OffsetY, 0.001);
    }

    [TestMethod]
    public void Resolve_PushIsClampedToPinHeight()
    {
        // next item already at the very top would be pinned itself; one just past it must not push further than -Pin
        var p = PinnedHeaderResolver.Resolve(new[] { C(-500, true), C(0.8, true) }, Pin);
        Assert.AreEqual(0, p!.Value.Index);
        Assert.AreEqual(-Pin + 0.8, p.Value.OffsetY, 0.001);
    }

    [TestMethod]
    public void IsPinnable_FalseForSectionCommentBlank_TrueForSong()
    {
        Assert.IsFalse(PinnedHeaderResolver.IsPinnable(new SectionHeadingItem()));
        Assert.IsFalse(PinnedHeaderResolver.IsPinnable(new CommentItem()));
        Assert.IsFalse(PinnedHeaderResolver.IsPinnable(new BlankItem()));
        Assert.IsTrue(PinnedHeaderResolver.IsPinnable(new SongItem()));
    }

    [TestMethod]
    public void Resolve_HeaderInset_PinsOnlyOnceTheHeaderItselfReachesTheTop()
    {
        // the card's header sits 15 px below its container top: not pinned until the header, not the card edge, is at the top
        Assert.IsNull(PinnedHeaderResolver.Resolve(new[] { C(-14, true) }, Pin, headerInset: 15));
        Assert.AreEqual(0, PinnedHeaderResolver.Resolve(new[] { C(-15, true) }, Pin, headerInset: 15)!.Value.Index);
    }

    [TestMethod]
    public void Resolve_HeaderInset_PushStartsWhenTheNextHeaderEntersThePin()
    {
        // next card top at 45 => its header at 60, 30 px inside the 90 px pin
        var p = PinnedHeaderResolver.Resolve(new[] { C(-500, true), C(45, true) }, Pin, headerInset: 15);
        Assert.AreEqual(-30, p!.Value.OffsetY, 0.001);
        // and at -15 the next one is pinned itself, the previous pin fully gone: no jump at the handoff
        var q = PinnedHeaderResolver.Resolve(new[] { C(-500, true), C(-15, true) }, Pin, headerInset: 15);
        Assert.AreEqual(1, q!.Value.Index);
        Assert.AreEqual(0, q.Value.OffsetY);
    }
}

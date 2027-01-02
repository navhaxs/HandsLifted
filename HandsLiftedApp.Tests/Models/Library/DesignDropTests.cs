using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library;

[TestClass]
public class DesignDropTests
{
    private static Task Run(Action body) => DispatcherTestThread.Run(() =>
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        body();
        return Task.CompletedTask;
    });

    private static BaseSlideTheme Theme(SlideThemeType type) => new() { Name = "Blue", Type = type };

    private static CustomSlide TextSlide()
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = "words", Width = 400, Height = 200 });
        return slide;
    }

    private static MediaGroupItemInstance Group(params CustomSlide[] slides)
    {
        var group = new MediaGroupItemInstance(new PlaylistInstance());
        foreach (var slide in slides) group.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        return group;
    }

    [TestMethod]
    public Task Song_AcceptsSongAndGeneral_RefusesScripture() => Run(() =>
    {
        var song = SongItemInstance.NewDraft(new PlaylistInstance());

        foreach (var type in new[] { SlideThemeType.SongTheme, SlideThemeType.General })
        {
            var plan = DesignDrop.Plan(Theme(type), song);

            Assert.IsNotNull(plan);
            Assert.AreEqual(DesignDropEffect.Link, plan.Effect);
            Assert.IsNull(plan.Kind);
            Assert.AreEqual(0, plan.Slides.Count);
            Assert.AreEqual("Link \"Blue\" to song", plan.Text);
        }

        Assert.IsNull(DesignDrop.Plan(Theme(SlideThemeType.ScriptureTheme), song));
    });

    [TestMethod]
    public Task Scripture_AcceptsScriptureAndGeneral_RefusesSong() => Run(() =>
    {
        var scripture = new ScriptureItemInstance(new PlaylistInstance());

        foreach (var type in new[] { SlideThemeType.ScriptureTheme, SlideThemeType.General })
        {
            var plan = DesignDrop.Plan(Theme(type), scripture);

            Assert.IsNotNull(plan);
            Assert.AreEqual(DesignDropEffect.Link, plan.Effect);
            Assert.IsNull(plan.Kind);
            Assert.AreEqual("Link \"Blue\" to scripture", plan.Text);
        }

        Assert.IsNull(DesignDrop.Plan(Theme(SlideThemeType.SongTheme), scripture));
    });

    [TestMethod]
    public Task MissingSong_IsRefused() => Run(() =>
    {
        var song = new SongItemInstance(new PlaylistInstance()) { SongId = Guid.NewGuid() };
        Assert.IsNull(song.ResolvedSong);

        Assert.IsNull(DesignDrop.Plan(Theme(SlideThemeType.SongTheme), song));
    });

    [TestMethod]
    public Task Group_WholeItem_CountsOnlySlidesWithABox() => Run(() =>
    {
        var first = TextSlide();
        var second = TextSlide();
        var group = Group(first, new CustomSlide(), second);
        group.Items.Add(new MediaGroupItem.MediaItem());

        foreach (var (type, kind) in new[]
                 {
                     (SlideThemeType.SongTheme, ThemeLayoutKind.Stanza),
                     (SlideThemeType.ScriptureTheme, ThemeLayoutKind.FollowingSlides),
                     (SlideThemeType.General, ThemeLayoutKind.Slide),
                 })
        {
            var plan = DesignDrop.Plan(Theme(type), group);

            Assert.IsNotNull(plan);
            Assert.AreEqual(DesignDropEffect.Apply, plan.Effect);
            Assert.AreEqual(kind, plan.Kind);
            CollectionAssert.AreEqual(new[] { first, second }, plan.Slides.ToList());
            Assert.AreEqual("Apply \"Blue\" to 2 slides", plan.Text);
        }

        Assert.AreEqual("Apply \"Blue\" to 1 slide",
            DesignDrop.Plan(Theme(SlideThemeType.General), Group(TextSlide()))!.Text);
    });

    [TestMethod]
    public Task Group_NoEligibleSlide_IsRefused() => Run(() =>
    {
        var group = Group(new CustomSlide());
        group.Items.Add(new MediaGroupItem.MediaItem());

        Assert.IsNull(DesignDrop.Plan(Theme(SlideThemeType.General), group));
    });

    [TestMethod]
    public Task Group_OneSlide() => Run(() =>
    {
        var slide = TextSlide();
        var empty = new CustomSlide();
        var group = Group(slide, TextSlide(), empty);
        var theme = Theme(SlideThemeType.General);

        var plan = DesignDrop.Plan(theme, group, slide);

        Assert.IsNotNull(plan);
        CollectionAssert.AreEqual(new[] { slide }, plan.Slides.ToList());
        Assert.AreEqual("Apply \"Blue\" to slide", plan.Text);
        Assert.IsNull(DesignDrop.Plan(theme, group, TextSlide()), "a slide of another group");
        Assert.IsNull(DesignDrop.Plan(theme, group, empty), "a slide without a box");
    });

    [TestMethod]
    public Task Group_MarkedSlide_AppliesToAllMarked() => Run(() =>
    {
        var first = TextSlide();
        var second = TextSlide();
        var third = TextSlide();
        var empty = new CustomSlide();
        var group = Group(first, second, third, empty);
        var theme = Theme(SlideThemeType.General);
        var marked = new[] { third, empty, first };

        var plan = DesignDrop.Plan(theme, group, first, marked);

        Assert.IsNotNull(plan);
        CollectionAssert.AreEqual(new[] { first, third }, plan.Slides.ToList());
        Assert.AreEqual("Apply \"Blue\" to 2 slides", plan.Text);

        var unmarked = DesignDrop.Plan(theme, group, second, marked);

        Assert.IsNotNull(unmarked);
        CollectionAssert.AreEqual(new[] { second }, unmarked.Slides.ToList());
        Assert.AreEqual("Apply \"Blue\" to slide", unmarked.Text);
    });

    [TestMethod]
    public Task SlideBlock_BehavesLikeGroup() => Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "DesignDropTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var block = new SlideBlockItem { Title = "Notices" };
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide() });
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide() });
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Notices.slideblock.xml"), dir);
            using var item = new SlideBlockItemInstance(new PlaylistInstance()) { SlideBlockId = block.UUID };

            var plan = DesignDrop.Plan(Theme(SlideThemeType.SongTheme), item);

            Assert.IsNotNull(plan);
            Assert.AreEqual(DesignDropEffect.Apply, plan.Effect);
            Assert.AreEqual(ThemeLayoutKind.Stanza, plan.Kind);
            Assert.AreEqual("Apply \"Blue\" to 2 slides", plan.Text);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { } // a debounced write-through save can still land
        }
    });

    [TestMethod]
    public Task PdfItemAndSectionHeading_AreRefused() => Run(() =>
    {
        var pdf = new PDFSlidesGroupItemInstance(new PlaylistInstance());
        pdf.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide() });
        var theme = Theme(SlideThemeType.General);

        Assert.IsNull(DesignDrop.Plan(theme, pdf));
        Assert.IsNull(DesignDrop.Plan(theme, new SectionHeadingItem()));
    });
}

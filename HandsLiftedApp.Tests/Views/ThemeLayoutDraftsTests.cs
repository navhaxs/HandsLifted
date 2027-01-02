using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using TitleBuilder = HandsLiftedApp.Rendering.Builders.SongTitleSlideSpecBuilder;

namespace HandsLiftedApp.Tests.Views;

[TestClass]
public class ThemeLayoutDraftsTests
{
    private static Task OnUiThread(Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    private static BaseSlideTheme Theme(SlideThemeType type, Action<BaseSlideTheme>? configure = null)
    {
        var theme = new BaseSlideTheme
        {
            Name = type.ToString(), Type = type, FontFamilyAsText = "Arial", FontSize = 90,
            BackgroundColour = ArgbColor.Parse("#14213d"),
        };
        configure?.Invoke(theme);
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static (ThemeLayoutDrafts Drafts, ThemeEditHistory History) Open(BaseSlideTheme theme) =>
        (new ThemeLayoutDrafts(), new ThemeEditHistory(new ObservableCollection<BaseSlideTheme> { theme }));

    private static TextElement Box(CustomSlide slide, TextRole role) =>
        slide.SlideElements.OfType<TextElement>().Single(e => e.Role == role);

    [TestMethod]
    public Task OpeningALayout_ChangesNothing_AndWritesNoFile() => OnUiThread(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "ThemeDrafts_" + Guid.NewGuid().ToString("N"));
        using var library = new SlideThemeLibrary(() => null, a => a());
        library.Initialize(folder, null);
        try
        {
            var theme = Theme(SlideThemeType.SongTheme);
            library.Themes.Add(theme);
            library.FlushPendingSaves();
            var file = Directory.GetFiles(folder).Single();
            var written = File.GetLastWriteTimeUtc(file);
            var bytes = File.ReadAllBytes(file);

            var history = new ThemeEditHistory(library.Themes);
            using var drafts = new ThemeLayoutDrafts();
            foreach (var kind in Enum.GetValues<ThemeLayoutKind>())
            {
                var draft = drafts.For(theme, kind);
                Assert.AreSame(draft, drafts.For(theme, kind), "the same draft while the theme is unchanged");
            }

            Dispatcher.UIThread.RunJobs();
            library.FlushPendingSaves();

            Assert.IsNull(theme.LayoutsXml);
            Assert.IsFalse(history.Stack.CanUndo);
            Assert.AreEqual(written, File.GetLastWriteTimeUtc(file));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task MovingABox_AttachesEveryLayoutOfTheType_AsOneStep() => OnUiThread(() =>
    {
        var theme = Theme(SlideThemeType.SongTheme);
        var (drafts, history) = Open(theme);
        var stanzaBefore = Stanza(theme);
        var titleBefore = Title(theme);
        var draft = drafts.For(theme, ThemeLayoutKind.Stanza);
        var body = Box(draft, TextRole.Body);

        body.X += 1;
        Dispatcher.UIThread.RunJobs();

        Assert.AreSame(draft, theme.StanzaLayout, "the editor's object is the theme's layout now");
        Assert.AreSame(draft, drafts.For(theme, ThemeLayoutKind.Stanza));
        Assert.IsNotNull(theme.SongTitleLayout);
        Assert.IsNull(theme.SlideLayout);
        Assert.IsNull(theme.FirstSlideLayout);
        Assert.AreEqual("Undo Move Element", history.Stack.UndoMenuText);
        AssertWithinAPixel(stanzaBefore, Stanza(theme));
        AssertWithinAPixel(titleBefore, Title(theme));

        // carrying on is the same step
        body.X += 1;
        body.Y += 5;
        history.Stack.Undo();

        Assert.IsNull(theme.LayoutsXml);
        Assert.IsFalse(history.Stack.CanUndo);
        var fresh = drafts.For(theme, ThemeLayoutKind.Stanza);
        Assert.AreNotSame(draft, fresh);
        Assert.AreEqual(50, Box(fresh, TextRole.Body).X);

        history.Stack.Redo();
        Assert.AreEqual(52, Box(drafts.For(theme, ThemeLayoutKind.Stanza), TextRole.Body).X);
    });

    [TestMethod]
    public Task GeneralAndScriptureThemes_AttachTheirOwnLayouts() => OnUiThread(() =>
    {
        var general = Theme(SlideThemeType.General);
        var (drafts, history) = Open(general);
        Box(drafts.For(general, ThemeLayoutKind.Slide), TextRole.Body).Text = "changed";
        Assert.IsNotNull(general.SlideLayout);
        Assert.IsNull(general.StanzaLayout);
        Assert.AreEqual("Undo Edit Text", history.Stack.UndoMenuText);

        var scripture = Theme(SlideThemeType.ScriptureTheme);
        (drafts, history) = Open(scripture);
        drafts.For(scripture, ThemeLayoutKind.FirstSlide).SlideElements.Add(new ImageElement { FilePath = "logo.png" });
        Assert.AreEqual(3, scripture.FirstSlideLayout!.SlideElements.Count);
        Assert.IsNotNull(scripture.FollowingSlidesLayout);
        Assert.IsNull(scripture.SlideLayout);
        Assert.AreEqual("Undo Add Element", history.Stack.UndoMenuText);
        history.Stack.Undo();
        Assert.IsNull(scripture.LayoutsXml);
        Assert.IsFalse(history.Stack.CanUndo);
    });

    [TestMethod]
    public Task AThemeWithSomeLayouts_GainsOnlyTheEditedOne() => OnUiThread(() =>
    {
        var theme = Theme(SlideThemeType.SongTheme,
            t => t.StanzaLayout = ThemeLayoutDrafts.FromSnapshot(
                ThemeLayouts.Resolve(t.ToSnapshot(), ThemeLayoutKind.Stanza)));
        var (drafts, history) = Open(theme);
        Assert.AreSame(theme.StanzaLayout, drafts.For(theme, ThemeLayoutKind.Stanza));

        drafts.For(theme, ThemeLayoutKind.Slide).BackgroundArgb = ArgbColor.Parse("Red");

        Assert.IsNotNull(theme.SlideLayout);
        Assert.IsNull(theme.SongTitleLayout);
        Assert.AreEqual("Undo Change Background", history.Stack.UndoMenuText);
        history.Stack.Undo();
        Assert.IsNull(theme.SlideLayout);
        Assert.IsNotNull(theme.StanzaLayout);
    });

    [TestMethod]
    public Task ADraftMadeBeforeTheThemeChanged_IsReplaced_AndCannotAttach() => OnUiThread(() =>
    {
        var theme = Theme(SlideThemeType.SongTheme);
        var (drafts, _) = Open(theme);
        var stale = drafts.For(theme, ThemeLayoutKind.Stanza);

        theme.FontSize = 60;
        Dispatcher.UIThread.RunJobs();
        Box(stale, TextRole.Body).X += 1;
        Assert.IsNull(theme.LayoutsXml);

        var fresh = drafts.For(theme, ThemeLayoutKind.Stanza);
        Assert.AreNotSame(stale, fresh);
        Assert.AreEqual(60, Box(fresh, TextRole.Body).FontSize);
    });

    [TestMethod]
    public Task ABatch_IsOneStep_AndComparesOnlyWhatChanged() => OnUiThread(() =>
    {
        var theme = Theme(SlideThemeType.SongTheme);
        var (drafts, history) = Open(theme);
        var body = Box(drafts.For(theme, ThemeLayoutKind.Stanza), TextRole.Body);

        using (history.BeginBatch(null))
        {
            for (var i = 0; i < 20; i++) body.Width -= 2;
            Assert.IsFalse(history.Stack.CanUndo, "nothing is recorded until the batch ends");
        }

        Assert.AreEqual("Undo Resize Element", history.Stack.UndoMenuText);
        history.Stack.Undo();
        Assert.IsNull(theme.LayoutsXml);
        Assert.IsFalse(history.Stack.CanUndo);
    });

    // Every layout a draft is made of renders, through the builders, as the theme did without it. Readings are not
    // shrunk here: unsaved, the First slide's body moves up as the header above it shrinks, while a saved layout's body
    // box stays where it is (a few pixels lower at a shrunk size).
    [TestMethod]
    public Task ALayoutMadeFromAResolvedOne_RendersTheSame() => OnUiThread(() =>
    {
        var variants = new (string Name, Action<BaseSlideTheme> Configure)[]
        {
            ("default", _ => { }),
            ("aligned", t =>
            {
                t.TextAlignment = SlideTextAlignment.Left;
                t.TitleTextAlignment = SlideTextAlignment.Right;
                t.TitleVerticalAlignment = SlideVerticalAlignment.Bottom;
                t.CopyrightTextAlignment = SlideTextAlignment.Left;
                t.FontSize = 87;
                t.LineHeightEm = 1.15M;
                t.AutofitEnabled = false;
            }),
            ("shadow", t =>
            {
                t.DropShadowOffsetX = 5;
                t.DropShadowOffsetY = 5;
                t.DropShadowBlurRadius = 8;
                t.AutofitMinFontSizeRatio = 0;
            }),
        };
        var failures = new StringBuilder();
        var compared = 0;

        foreach (var (name, configure) in variants)
        foreach (var kind in Enum.GetValues<ThemeLayoutKind>())
        {
            var type = kind switch
            {
                ThemeLayoutKind.Slide => SlideThemeType.General,
                ThemeLayoutKind.SongTitle or ThemeLayoutKind.Stanza => SlideThemeType.SongTheme,
                _ => SlideThemeType.ScriptureTheme,
            };
            var theme = Theme(type, t =>
            {
                configure(t);
                t.ScriptureMaxShrinkRatio = 0;
            });
            var expected = Render(theme, kind);

            var layout = ThemeLayoutDrafts.FromSnapshot(ThemeLayouts.Resolve(theme.ToSnapshot(), kind));
            // every layout of the type, as an edit attaches them
            var other = ThemeLayoutDrafts.KindsOf(type).Append(kind).Distinct()
                .ToDictionary(k => k, k => k == kind
                    ? layout
                    : ThemeLayoutDrafts.FromSnapshot(ThemeLayouts.Resolve(theme.ToSnapshot(), k)));
            CustomSlide? Of(ThemeLayoutKind k) => other.TryGetValue(k, out var s) ? s : null;
            theme.SetLayouts(Of(ThemeLayoutKind.Slide), Of(ThemeLayoutKind.SongTitle), Of(ThemeLayoutKind.Stanza),
                Of(ThemeLayoutKind.FirstSlide), Of(ThemeLayoutKind.FollowingSlides));
            Dispatcher.UIThread.RunJobs();

            var actual = Render(theme, kind);
            AssertWithinAPixel(expected, actual);
            // A box is on whole pixels. Where the unsaved layout is not (a reading's body starts below a header
            // 140.4 high), the text moves by that fraction, which a pixel comparison cannot forgive.
            if (expected.Elements.Zip(actual.Elements)
                .Any(e => Math.Abs(e.First.Bounds.Top - e.Second.Bounds.Top) > 0.05f)) continue;

            var difference = Difference(expected, actual);
            if (difference != null) failures.AppendLine($"{name} {kind}: {difference}");
            compared++;
        }

        Assert.AreEqual("", failures.ToString());
        Assert.IsTrue(compared >= 12, $"only {compared} of 15 layouts were compared pixel for pixel");
    });

    private static SlideRenderSpec Stanza(BaseSlideTheme theme) =>
        SongSlideSpecBuilder.Build(ThemePreviewSpecBuilder.SampleLyrics, theme, false);

    private static SlideRenderSpec Title(BaseSlideTheme theme) => TitleBuilder.Build(
        "Come Thou Fount of Every Blessing", ThemePreviewSpecBuilder.SampleCopyright, theme.ToSnapshot(), false);

    private static SlideRenderSpec Render(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        if (kind is ThemeLayoutKind.Slide or ThemeLayoutKind.Stanza) return Stanza(theme);
        if (kind == ThemeLayoutKind.SongTitle) return Title(theme);

        var verses = Enumerable.Range(16, 5)
            .Select(v => new ScriptureVerseRef(3, v, ThemePreviewSpecBuilder.SampleVerseText)).ToList();
        var pages = ScriptureParagraphLayoutEngine.Paginate(verses, "John 3:16-20", theme);
        var page = pages[kind == ThemeLayoutKind.FirstSlide ? 0 : 1];
        return ScriptureParagraphSpecBuilder.Build(theme, page.Lines, page.FontSize);
    }

    private static void AssertWithinAPixel(SlideRenderSpec expected, SlideRenderSpec actual)
    {
        Assert.AreEqual(expected.Elements.Count, actual.Elements.Count);
        foreach (var (a, b) in expected.Elements.Zip(actual.Elements))
        {
            Assert.AreEqual(a.Bounds.Left, b.Bounds.Left, 1.01f);
            Assert.AreEqual(a.Bounds.Top, b.Bounds.Top, 1.01f);
            Assert.AreEqual(a.Bounds.Width, b.Bounds.Width, 1.01f);
            Assert.AreEqual(a.Bounds.Height, b.Bounds.Height, 1.01f);
        }
    }

    // the golden images' tolerance: a channel differing by more than 16 in more than 0.2% of the pixels
    private static string? Difference(SlideRenderSpec expected, SlideRenderSpec actual)
    {
        using var a = SlideRenderer.RenderToSKBitmap(expected);
        using var b = SlideRenderer.RenderToSKBitmap(actual);
        SKColor[] pa = a.Pixels, pb = b.Pixels;
        var differing = 0;
        for (var i = 0; i < pa.Length; i++)
        {
            var d = Math.Max(Math.Abs(pa[i].Red - pb[i].Red),
                Math.Max(Math.Abs(pa[i].Green - pb[i].Green), Math.Abs(pa[i].Blue - pb[i].Blue)));
            if (d > 16) differing++;
        }

        var fraction = (double)differing / pa.Length;
        return fraction > 0.002 ? $"{fraction:P2} of the pixels differ" : null;
    }
}

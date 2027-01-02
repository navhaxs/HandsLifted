using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>A design with more than one layout cycles through them while the mouse is over its tile.</summary>
[TestClass]
public class DesignTileHoverTests
{
    private static BaseSlideTheme Theme(string name, SlideThemeType type) =>
        new() { Name = name, Type = type, FontFamilyAsText = "Arial", FontSize = 90 };

    /// <summary>Runs with the designs in the open gallery and a short hover step.</summary>
    // themes are built inside the session: ReactiveUI is initialised by it
    private static Task WithPanel(Func<BaseSlideTheme[]> designs,
        Func<MainWindow, DesignGallery, BaseSlideTheme[], Task> body) =>
        HeadlessSession.Run(async () =>
        {
            var themes = designs();
            var step = DesignTile.HoverStep;
            DesignTile.HoverStep = TimeSpan.FromMilliseconds(300);
            try
            {
                var main = UiTestHelpers.OpenMainWindow(1536, 912);
                var vm = Globals.Instance.MainViewModel;
                vm.Playlist.Designs.Clear();
                foreach (var theme in themes) vm.Playlist.Designs.Add(theme);
                UiTestHelpers.Settle();

                var toggle = main.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(b => b.Name == "DesignerToggleButton");
                main.Click(toggle);
                var gallery = main.GetVisualDescendants().OfType<DesignGallery>().Single();
                await body(main, gallery, themes);
                main.Close();
            }
            finally
            {
                DesignTile.HoverStep = step;
            }
        });

    private static DesignTile Tile(DesignGallery gallery, BaseSlideTheme theme) =>
        gallery.GetVisualDescendants().OfType<DesignTile>().Single(t => ReferenceEquals(t.Design, theme));

    private static ThemePreviewImage Picture(DesignTile tile) =>
        tile.GetVisualDescendants().OfType<ThemePreviewImage>().Single();

    private static ProgressBar Progress(DesignTile tile) =>
        tile.GetVisualDescendants().OfType<ProgressBar>().Single(p => p.Name == "HoverProgress");

    private static TextBlock Caption(DesignTile tile) =>
        tile.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "HoverCaption");

    private static void Hover(MainWindow main, Control target)
    {
        main.MouseMove(target.CentreIn(main));
        UiTestHelpers.Settle();
    }

    private static void Leave(MainWindow main)
    {
        main.MouseMove(new Point(5, 5));
        UiTestHelpers.Settle();
    }

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.IsTrue(clock.ElapsedMilliseconds < 20000, what);
            await Task.Delay(20);
            UiTestHelpers.Settle();
        }
    }

    [TestMethod]
    public Task Hover_CyclesLayouts()
    {
        return WithPanel(() => new[]
        {
            Theme("Worship", SlideThemeType.SongTheme), Theme("Reading", SlideThemeType.ScriptureTheme),
        }, async (main, gallery, themes) =>
        {
            var (song, scripture) = (themes[0], themes[1]);
            var cases = new[]
            {
                (Theme: song, Captions: new[] { "Song title", "Stanza", "Song title" },
                    Kinds: new ThemeLayoutKind?[] { ThemeLayoutKind.SongTitle, ThemeLayoutKind.Stanza, ThemeLayoutKind.SongTitle }),
                (Theme: scripture, Captions: new[] { "First slide", "Following slides", "First slide" },
                    Kinds: new ThemeLayoutKind?[]
                        { ThemeLayoutKind.FirstSlide, ThemeLayoutKind.FollowingSlides, ThemeLayoutKind.FirstSlide }),
            };

            foreach (var (theme, captions, kinds) in cases)
            {
                var tile = Tile(gallery, theme);
                var picture = Picture(tile);
                var bar = Progress(tile);
                var caption = Caption(tile);
                Assert.IsFalse(bar.IsEffectivelyVisible);
                Assert.IsFalse(caption.IsEffectivelyVisible);
                var size = tile.Bounds.Size;

                // recorded as they change, so a slow poll cannot miss a step
                var shownCaptions = new List<string?>();
                var shownKinds = new List<ThemeLayoutKind?>();
                var values = new List<double>();
                caption.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBlock.TextProperty) shownCaptions.Add(caption.Text);
                };
                picture.PropertyChanged += (_, e) =>
                {
                    if (e.Property == ThemePreviewImage.LayoutKindProperty) shownKinds.Add(picture.LayoutKind);
                };
                bar.PropertyChanged += (_, e) =>
                {
                    if (e.Property == RangeBase.ValueProperty) values.Add(bar.Value);
                };

                Hover(main, tile);
                Assert.IsTrue(tile.IsPreviewPlaying);
                Assert.IsTrue(bar.IsEffectivelyVisible);
                Assert.IsTrue(caption.IsEffectivelyVisible);
                Assert.AreEqual(0d, bar.Minimum);
                Assert.AreEqual(1d, bar.Maximum);

                await WaitFor(() => shownCaptions.Count >= 3, $"{theme.Name} did not cycle");
                CollectionAssert.AreEqual(captions, shownCaptions.Take(3).ToArray());
                CollectionAssert.AreEqual(kinds, shownKinds.Take(3).ToArray());
                await WaitFor(() => values.Zip(values.Skip(1)).Any(p => p.First > 0 && p.Second > p.First),
                    "the progress bar did not advance");
                Assert.IsTrue(values.All(v => v >= 0 && v <= 1));

                Assert.AreEqual(size, tile.Bounds.Size, "the preview changes the tile's size");
                Assert.IsTrue(bar.Bounds.Width <= picture.Bounds.Width && bar.Bounds.Width > picture.Bounds.Width - 4,
                    $"bar {bar.Bounds.Width} of {picture.Bounds.Width}");
                main.Screenshot("design-hover-" + theme.Name);
                Leave(main);
            }
        });
    }

    [TestMethod]
    public Task Hover_GeneralDoesNothing()
    {
        return WithPanel(() => new[] { Theme("Plain", SlideThemeType.General) }, async (main, gallery, themes) =>
        {
            var general = themes[0];
            var tile = Tile(gallery, general);
            Hover(main, tile);
            await Task.Delay(400);
            UiTestHelpers.Settle();

            Assert.IsFalse(tile.IsPreviewPlaying);
            Assert.IsNull(Picture(tile).LayoutKind);
            Assert.IsFalse(Progress(tile).IsEffectivelyVisible);
            Assert.IsFalse(Caption(tile).IsEffectivelyVisible);
        });
    }

    [TestMethod]
    public Task Leave_RestoresTheUsualPicture()
    {
        return WithPanel(() => new[] { Theme("Worship", SlideThemeType.SongTheme) }, async (main, gallery, themes) =>
        {
            var song = themes[0];
            var tile = Tile(gallery, song);
            var usual = Picture(tile).Source;
            Hover(main, tile);
            await WaitFor(() => Picture(tile).LayoutKind == ThemeLayoutKind.Stanza, "no second layout");

            Leave(main);

            Assert.IsFalse(tile.IsPreviewPlaying);
            Assert.IsNull(Picture(tile).LayoutKind);
            Assert.AreSame(usual, Picture(tile).Source);
            Assert.IsFalse(Progress(tile).IsEffectivelyVisible);
            Assert.IsFalse(Caption(tile).IsEffectivelyVisible);

            // and a second hover starts from the first layout again (a long step, so the clock cannot move it on)
            DesignTile.HoverStep = TimeSpan.FromMinutes(1);
            Hover(main, tile);
            Assert.AreEqual(ThemeLayoutKind.SongTitle, Picture(tile).LayoutKind);
            Assert.IsTrue(Progress(tile).Value < 0.5, $"progress {Progress(tile).Value}");
        });
    }

    [TestMethod]
    public Task RemovingAHoveredDesign_StopsItsTimer()
    {
        return WithPanel(() => new[]
        {
            Theme("Worship", SlideThemeType.SongTheme), Theme("Other", SlideThemeType.SongTheme),
        }, (main, gallery, themes) =>
        {
            var song = themes[0];
            var tile = Tile(gallery, song);
            var picture = Picture(tile);
            Hover(main, tile);
            Assert.IsTrue(tile.IsPreviewPlaying);

            Globals.Instance.MainViewModel.Playlist.Designs.Remove(song);
            UiTestHelpers.Settle();

            Assert.IsFalse(tile.IsPreviewPlaying);
            Assert.IsNull(picture.LayoutKind);
            return Task.CompletedTask;
        });
    }
}

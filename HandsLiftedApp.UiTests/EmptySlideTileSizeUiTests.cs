using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class EmptySlideTileSizeUiTests
{
    private static Point PositionInGroup(Control control) => control.TranslatePoint(default,
        control.GetVisualAncestors().OfType<Grid>().First(g => g.Name == "DropContainer"))!.Value;

    // The "+" tile of an empty group stands where a slide would be, so the size slider must size it like one.
    [TestMethod]
    public Task EmptyGroupsPlusTile_FollowsTheThumbnailSizeSlider() => HeadlessSession.Run(() =>
    {
        var main = UiTestHelpers.OpenMainWindow();
        var preferences = Globals.Instance.AppPreferences!;
        var previous = preferences.SlideThumbnailSizeMultiplier;
        try
        {
            preferences.SlideThumbnailSizeMultiplier = 80;
            var playlist = Globals.Instance.MainViewModel!.Playlist;
            playlist.Items.Clear();
            var group = new MediaGroupItemInstance(playlist) { Title = "Notices" };
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
            group.GenerateSlides();
            playlist.Items.Add(group);
            playlist.Items.Add(new MediaGroupItemInstance(playlist) { Title = "Empty" });
            UiTestHelpers.Settle();

            // grows, shrinks and stretches to fill a row
            foreach (var size in new double[] { 80, 150, 40, 300, 80 })
            {
                preferences.SlideThumbnailSizeMultiplier = size;
                UiTestHelpers.Settle();

                var slide = main.GetVisualDescendants().OfType<Control>()
                    .Single(c => c.Name == "PART_Thumbnail" && c.IsEffectivelyVisible);
                var tile = main.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Name == "EmptySlideTile" && b.IsEffectivelyVisible);
                if (size == 40) main.Screenshot("empty-slide-tile");

                Assert.AreEqual(slide.Bounds.Width, tile.Bounds.Width, 1.5, $"width at {size}");
                Assert.AreEqual(slide.Bounds.Height, tile.Bounds.Height, 1.5, $"height at {size}");
                // same place within its group as the slide is within its own
                var slideAt = PositionInGroup(slide);
                var tileAt = PositionInGroup(tile);
                Assert.AreEqual(slideAt.X, tileAt.X, 1.5, $"left edge at {size}");
                Assert.AreEqual(slideAt.Y, tileAt.Y, 1.5, $"top edge at {size}");
            }
        }
        finally
        {
            preferences.SlideThumbnailSizeMultiplier = previous;
            main.Close();
        }
    });
}

using Avalonia.Controls;
using Avalonia.LogicalTree;
using HandsLiftedApp.Core.Render.Ndi;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.UiTests.Support;
using HandsLiftedApp.Views.Designer;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class LowerThirdPreviewTests
{
    // Each needs its own id: SongSlide equality is by id, and an equal DataContext is no change.
    private static SongSlide Song(string text) => new(null, null, text) { Text = text };

    [TestMethod]
    public Task NotOnScreen_DrawsNothing() => HeadlessSession.Run(() =>
    {
        var window = UiTestHelpers.OpenMainWindow();
        var designer = window.GetLogicalDescendants().OfType<DesignerView>().First();
        var preview = designer.GetLogicalDescendants().OfType<LowerThirdPreview>().Single();

        preview.DataContext = Song("Amazing grace");
        UiTestHelpers.Settle();

        Assert.IsNull(preview.Source);
    });

    [TestMethod]
    public Task OnScreen_DrawsIntoTheSameBitmapEachTime() => HeadlessSession.Run(() =>
    {
        var preview = new LowerThirdPreview { DataContext = Song("One") };
        var window = new Window { Content = preview, Width = 640, Height = 360 };
        window.Show();
        UiTestHelpers.Settle();
        var first = preview.Source;
        Assert.IsNotNull(first);

        UiTestHelpers.Screenshot(window, "lower-third-preview-one");
        preview.DataContext = Song("Two");
        UiTestHelpers.Settle();
        UiTestHelpers.Screenshot(window, "lower-third-preview-two");

        Assert.AreSame(first, preview.Source);
        window.Close();
    });
}

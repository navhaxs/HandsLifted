using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;
using HandsLiftedApp.Views.Designer;

namespace HandsLiftedApp.UiTests;

/// <summary>The "Designer" panel at the bottom of the main window: previews, and the way into the designer window.</summary>
[TestClass]
public class DesignerPanelUiTests
{
    private static BaseSlideTheme Theme(string name, SlideThemeType type) =>
        new() { Name = name, Type = type, FontFamilyAsText = "Arial", FontSize = 90 };

    private static (MainWindow Main, SlideThemeDesigner Panel) OpenPanel(params BaseSlideTheme[] themes)
    {
        var main = UiTestHelpers.OpenMainWindow(1536, 912);
        var vm = Globals.Instance.MainViewModel;
        vm.Playlist.Designs.Clear();
        foreach (var theme in themes) vm.Playlist.Designs.Add(theme);
        UiTestHelpers.Settle();

        var toggle = main.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "DesignerToggleButton");
        main.Click(toggle);
        var panel = main.GetVisualDescendants().OfType<DesignerView>().Single()
            .GetVisualDescendants().OfType<SlideThemeDesigner>().Single();
        Assert.IsTrue(panel.IsEffectivelyVisible);
        return (main, panel);
    }

    private static string[] Captions(SlideThemeDesigner panel) => panel.FindControl<Panel>("LayoutPreviews")!.Children
        .Select(c => c.GetVisualDescendants().OfType<TextBlock>().First().Text!).ToArray();

    private static SlideRenderSpec[] Specs(SlideThemeDesigner panel) => panel.FindControl<Panel>("LayoutPreviews")!
        .GetVisualDescendants().OfType<SlideCanvas>().Select(c => c.Spec!).ToArray();

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            UiTestHelpers.Settle();
            if (condition()) return;
            if (clock.ElapsedMilliseconds > 10000) Assert.Fail("Timed out waiting for " + what);
            await Task.Delay(20);
        }
    }

    [TestMethod]
    public async Task Panel_PreviewsTheLayouts_AndOpensTheDesignerOnTheSameTheme()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
            var (main, panel) = OpenPanel(song, scripture);

            panel.FindControl<ListBox>("songDesignsListBox")!.SelectedItem = song;
            UiTestHelpers.Settle();
            Assert.IsFalse(panel.FindControl<CustomSlideEditor>("LayoutEditor")!.IsEffectivelyVisible);
            Assert.IsNull(panel.FindControl<CustomSlideEditor>("LayoutEditor")!.DataContext, "no drafts in the panel");
            CollectionAssert.AreEqual(new[] { "Song title", "Stanza" }, Captions(panel));
            Assert.IsTrue(panel.FindControl<Control>("themeEditorPanel")!.IsEffectivelyVisible, "theme settings");
            var open = panel.FindControl<Button>("OpenDesignerButton")!;
            Assert.IsTrue(open.IsEffectivelyVisible);
            Assert.IsTrue(panel.FindControl<Panel>("LayoutPreviews")!.GetVisualDescendants().OfType<SlideCanvas>()
                .All(c => c.FindAncestorOfType<Viewbox>()!.Bounds.Width > 150), "the previews are too small to read");
            await Task.Delay(500); // thumbnails are debounced
            UiTestHelpers.Settle();
            main.Screenshot("designer-panel-song");

            // follows the theme
            var before = Specs(panel);
            song.FontSize = 50;
            await WaitFor(() => !ReferenceEquals(Specs(panel)[1], before[1]), "the preview to follow the theme");

            panel.FindControl<ListBox>("scriptureDesignsListBox")!.SelectedItem = scripture;
            UiTestHelpers.Settle();
            CollectionAssert.AreEqual(new[] { "First slide", "Following slides" }, Captions(panel));
            Assert.IsNull(scripture.LayoutsXml);
            main.Screenshot("designer-panel-scripture");

            // a change of type changes the previews with it
            scripture.Type = SlideThemeType.General;
            await WaitFor(() => Captions(panel).SequenceEqual(new[] { "Slide" }), "the general preview");
            scripture.Type = SlideThemeType.ScriptureTheme;
            await WaitFor(() => Captions(panel).Length == 2, "the scripture previews");

            main.Click(open);
            var designerWindow = panel.OpenedDesigner;
            Assert.IsNotNull(designerWindow, "no designer window");
            Assert.IsTrue(designerWindow.IsVisible);
            Assert.AreEqual(WindowState.Maximized, designerWindow.WindowState);
            var designer = designerWindow.GetVisualDescendants().OfType<SlideThemeDesigner>().Single();
            Assert.AreSame(scripture, designer.FindControl<ListBox>("scriptureDesignsListBox")!.SelectedItem);
            Assert.IsNull(designer.FindControl<ListBox>("songDesignsListBox")!.SelectedItem);
            Assert.IsTrue(designer.FindControl<CustomSlideEditor>("LayoutEditor")!.IsEffectivelyVisible);
            Assert.IsFalse(designer.FindControl<Button>("OpenDesignerButton")!.IsEffectivelyVisible);
            var zoomed = designer.FindControl<CustomSlideEditor>("LayoutEditor")!;
            Assert.IsTrue(zoomed.Bounds.Width > 700 && zoomed.Bounds.Height > 600, $"editor {zoomed.Bounds.Size}");
            designerWindow.Screenshot("designer-window-from-panel");

            // the slide follows the window's size (it is maximized after the editor's first layout)
            var canvas = zoomed.FindControl<CustomSlideDesigner>("VisualEditor")!;
            var zoom = canvas.ZoomPercent;
            designerWindow.WindowState = WindowState.Normal;
            designerWindow.Width = 1900;
            designerWindow.Height = 1100;
            await WaitFor(() => canvas.ZoomPercent > zoom * 1.3, $"the slide to be refitted (zoom {canvas.ZoomPercent} of {zoom})");

            designerWindow.Close();
            main.Close();
        });
    }

    [TestMethod]
    public Task Panel_KeepsTheLogoAndCaptionsTabs() => HeadlessSession.Run(() =>
    {
        var (main, _) = OpenPanel(Theme("Worship", SlideThemeType.SongTheme));
        var tabs = main.GetVisualDescendants().OfType<DesignerView>().Single()
            .GetVisualDescendants().OfType<TabControl>().First();
        CollectionAssert.AreEqual(new[] { "Design", "Logo", "Captions" },
            tabs.Items.Cast<TabItem>().Select(t => ((TextBlock)t.Header!).Text).ToArray());
        main.Close();
    });
}

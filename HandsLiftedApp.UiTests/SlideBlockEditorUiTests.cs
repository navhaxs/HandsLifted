using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data;
using HandsLiftedApp.Rendering;
using MediaGroupItemEditor = HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor.MediaGroupItemEditor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SlideBlockEditorUiTests
{
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            Thread.Sleep(50);
        }

        return condition();
    }

    private static int SlideCount(string file) =>
        System.Xml.Linq.XDocument.Load(file).Descendants().Count(e => e.Name.LocalName == "SlideData");

    private static SlideBlockItem TwoSlideBlock(string dir)
    {
        var block = new SlideBlockItem { Title = "Confession" };
        for (var i = 0; i < 2; i++)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = $"Line {i + 1}", X = 20, Y = 20, Width = 600, Height = 200 });
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Confession.slideblock.xml"), dir);
        return block;
    }

    [TestMethod]
    public Task SelectItemIn_OpensTheGroupEditorOnTheRequestedSlide() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditorUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            MediaGroupItemEditor.SelectItemIn(window, 1);
            UiTestHelpers.Settle();

            var strip = window.GetVisualDescendants().OfType<MediaGroupItemEditor>().First()
                .FindControl<ListBox>("Thumbstrip")!;
            Assert.AreEqual(1, strip.SelectedIndex, "the editor did not jump to the second slide");
            var zoom = window.GetVisualDescendants().OfType<Avalonia.Controls.PanAndZoom.ZoomBorder>().First();
            Assert.IsTrue(zoom.ZoomX < 1.0 && zoom.ZoomX > 0, "the slide is not fitted to the canvas (still at 100%?)");

            MediaGroupItemEditor.SelectItemIn(window, 99);
            UiTestHelpers.Settle();
            Assert.AreEqual(1, strip.SelectedIndex, "an out-of-range index must be ignored");
            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task AddingASlideInTheBlockEditor_WritesTheLibraryFile() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditorUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var block = TwoSlideBlock(dir);

            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            Assert.IsTrue(SlideBlockEditorWindow.IsOpen(block.UUID));
            Assert.AreSame(window, SlideBlockEditorWindow.Open(block), "one window per block");

            var insert = window.FindByText<Button>("Insert Item");
            Assert.IsNotNull(insert, "Insert Item button not found");
            window.Click(insert!);
            UiTestHelpers.Settle();
            Assert.IsTrue(insert.Flyout!.IsOpen, "Insert Item flyout did not open");
            var addSlide = insert.FindFlyoutMenuItem("Add Slide");
            Assert.IsNotNull(addSlide, "Add Slide menu item not found");
            addSlide!.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.AreEqual(3, block.Items.Count);
            var file = Path.Combine(dir, "Confession.slideblock.xml");
            Assert.IsTrue(WaitFor(() => File.Exists(file) && SlideCount(file) == 3),
                "the library file never got the third slide: " +
                (File.Exists(file) ? File.ReadAllText(file) : "(no file)"));

            window.Screenshot("slide-block-editor");

            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            Assert.IsTrue(vm.UndoStack.CanUndo, "the add is in the window's own history");

            window.Close();
            UiTestHelpers.Settle();
            Assert.IsFalse(SlideBlockEditorWindow.IsOpen(block.UUID));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    // a General theme whose Slide layout is unmistakably different from the block's boxes: low, wide, on blue
    private static BaseSlideTheme LowerBandTheme(string name)
    {
        var layout = new CustomSlide { BackgroundArgb = ArgbColor.Parse("#ff203a60") };
        layout.SlideElements.Add(new TextElement
            {
                Role = TextRole.Body, X = 100, Y = 620, Width = 1720, Height = 380, FontSize = 120,
                BackgroundArgb = ArgbColor.Transparent
            });
        var theme = new BaseSlideTheme { Name = name, Type = SlideThemeType.General };
        theme.SetLayouts(layout, null, null, null, null);
        return theme;
    }

    private static void WithThemes(Action<string, BaseSlideTheme> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditorUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var lower = LowerBandTheme("Lower band");
            var designs = Globals.Instance.MainViewModel!.Playlist.Designs;
            var added = new[]
            {
                new BaseSlideTheme { Name = "Hymns", Type = SlideThemeType.SongTheme },
                new BaseSlideTheme { Name = "Readings", Type = SlideThemeType.ScriptureTheme },
                lower,
            };
            foreach (var theme in added) designs.Add(theme);
            UiTestHelpers.Settle();
            try
            {
                body(dir, lower);
            }
            finally
            {
                foreach (var theme in added) designs.Remove(theme);
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    private static TextElement FirstBox(SlideBlockItem block, int slide) =>
        ((MediaGroupItem.SlideItem)block.Items[slide]).SlideData.SlideElements.OfType<TextElement>().First();

    private static bool Moved(SlideBlockItem block, int slide) => FirstBox(block, slide) is { X: 100, Y: 620, Width: 1720 };

    private static Button OpenThemeList(SlideBlockEditorWindow window)
    {
        var button = window.FindByText<Button>("Apply theme");
        Assert.IsNotNull(button, "Apply theme button not found");
        window.Click(button!);
        Assert.IsTrue(button!.Flyout!.IsOpen, "the theme list did not open");
        return button;
    }

    private static void Pick(Button button, string theme)
    {
        var item = button.FindFlyoutMenuItem(theme);
        Assert.IsNotNull(item, $"{theme} is not in the list");
        item!.ClickInPopup();
        UiTestHelpers.Settle();
    }

    // thumbnails and the canvas redraw after a debounce on the render queue
    private static void LetSlidesRender()
    {
        var end = DateTime.UtcNow.AddMilliseconds(1200);
        WaitFor(() => DateTime.UtcNow >= end);
    }

    [TestMethod]
    public Task ApplyTheme_FromTheList_RestylesEverySlide_AsOneStepThatCtrlZUndoes() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            var status = window.FindControl<TextBlock>("ApplyStatus")!;
            LetSlidesRender();
            window.Screenshot("slide-block-apply-theme-before");

            var button = OpenThemeList(window);
            var headers = ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Select(m => (string)m.Header!).ToList();
            CollectionAssert.IsSubsetOf(new[] { "General", "Lower band", "Song Themes", "Hymns", "Scripture Themes", "Readings" },
                headers);
            Assert.IsTrue(headers.IndexOf("General") < headers.IndexOf("Lower band"));
            Assert.IsTrue(headers.IndexOf("Lower band") < headers.IndexOf("Song Themes"));
            Assert.IsTrue(headers.IndexOf("Song Themes") < headers.IndexOf("Hymns"));
            Assert.IsFalse(button.FindFlyoutMenuItem("Song Themes")!.IsEnabled, "a group title cannot be picked");
            window.Screenshot("slide-block-apply-theme-list");

            Pick(button, "Lower band");

            Assert.IsTrue(Moved(block, 0) && Moved(block, 1), "both slides' boxes take the layout's position");
            Assert.AreEqual("Line 2", FirstBox(block, 1).Text, "the slide keeps its own text");
            Assert.AreEqual("Applied to 2 slides", status.Text);
            LetSlidesRender();
            window.Screenshot("slide-block-apply-theme-applied");

            var file = Path.Combine(dir, "Confession.slideblock.xml");
            Assert.IsTrue(WaitFor(() => File.Exists(file) && File.ReadAllText(file).Contains("<Y>620</Y>")),
                "the library file never got the new layout: " +
                (File.Exists(file) ? File.ReadAllText(file) : "(no file)"));

            // straight after applying, without clicking anywhere
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            UiTestHelpers.Settle();
            Assert.AreEqual((20, 20), (FirstBox(block, 0).X, FirstBox(block, 0).Y), "Ctrl+Z did not undo the apply");
            Assert.AreEqual((20, 20), (FirstBox(block, 1).X, FirstBox(block, 1).Y));
            Assert.IsFalse(vm.UndoStack.CanUndo, "the whole apply is one step");

            window.Click(window.FindByText<Button>("Redo")!);
            Assert.IsTrue(Moved(block, 0) && Moved(block, 1));
            window.Click(window.FindByText<Button>("Undo")!);
            Assert.IsFalse(Moved(block, 0) || Moved(block, 1));
            window.Close();
        }));

    [TestMethod]
    public Task ApplyTheme_WhileTypingIntoABox_KeepsWhatWasTyped() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var designer = window.GetVisualDescendants().OfType<CustomSlideDesigner>().First();
            designer.BeginEdit(FirstBox(block, 0), selectAll: true);
            UiTestHelpers.Settle();
            window.KeyTextInput("typed");
            UiTestHelpers.Settle();
            Assert.IsTrue(designer.IsEditing);

            Pick(OpenThemeList(window), "Lower band");

            Assert.IsFalse(designer.IsEditing);
            Assert.AreEqual("typed", FirstBox(block, 0).Text);
            Assert.IsTrue(Moved(block, 0));
            window.Click(window.FindByText<Button>("Undo")!);
            Assert.IsFalse(Moved(block, 0));
            Assert.AreEqual("typed", FirstBox(block, 0).Text, "undoing the theme must not take the typing with it");
            window.Close();
        }));

    // Nothing in this window replaces the slide list today (the group editor's Import is hidden for a block). If
    // something ever does, the history is about slides that are gone: undo would appear to do nothing.
    [TestMethod]
    public Task ReplacingTheBlockEditorsSlides_DropsTheApplyStep() => HeadlessSession.Run(() =>
        WithThemes((dir, theme) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            var slides = block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToList();
            window.ApplyTheme(theme, ThemeLayoutKind.Slide, slides);
            UiTestHelpers.Settle();
            Assert.IsTrue(vm.UndoStack.CanUndo);

            vm.Editing.Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>();
            UiTestHelpers.Settle();

            Assert.IsFalse(vm.UndoStack.CanUndo);
            Assert.IsFalse(vm.UndoStack.CanRedo);
            window.Close();
        }));
}

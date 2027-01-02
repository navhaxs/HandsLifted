using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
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

    private static List<(string Theme, MenuItem Tile)> ThemeTiles(Button button) =>
        ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Where(m => m.Classes.Contains("layoutTile"))
            .Select(m => (Caption(m), m)).ToList();

    private static void Pick(Button button, string theme)
    {
        var item = ThemeTiles(button).SingleOrDefault(t => t.Theme == theme).Tile;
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
            var headers = ((MenuFlyout)button.Flyout!).Items.OfType<Control>()
                .Select(i => i is MenuItem tile ? Caption(tile) : Heading(i)).ToList();
            CollectionAssert.IsSubsetOf(new[] { "General", "Lower band", "Song Themes", "Hymns", "Scripture Themes", "Readings" },
                headers);
            Assert.IsTrue(headers.IndexOf("General") < headers.IndexOf("Lower band"));
            Assert.IsTrue(headers.IndexOf("Lower band") < headers.IndexOf("Song Themes"));
            Assert.IsTrue(headers.IndexOf("Song Themes") < headers.IndexOf("Hymns"));
            var tiles = ThemeTiles(button);
            Assert.IsTrue(tiles.All(t => t.Tile.GetVisualDescendants().OfType<ThemePreviewImage>().Single().Source != null),
                "a theme has no preview");
            Assert.IsTrue(tiles.All(t => t.Tile.Bounds.Width is > 150 and < 170), "the previews are not tiles");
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

    [TestMethod]
    public Task SlideEditorAndWindowSteps_ShareOneHistory() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;

            FirstBox(block, 0).X = 300;                       // the open slide editor's edit
            GroupSlideEdits.RemoveAt(vm.Editing, 1, "Delete Slide", regenerate: false);
            UiTestHelpers.Settle();

            var undo = window.FindByText<Button>("Undo")!;
            window.Click(undo);
            Assert.AreEqual(2, block.Items.Count, "the delete was not undone first");
            Assert.AreEqual(300, FirstBox(block, 0).X);
            window.Click(undo);
            Assert.AreEqual(20, FirstBox(block, 0).X, "the window's button did not undo the slide edit");
            Assert.IsFalse(vm.UndoStack.CanUndo);
            window.Close();
        }));

    [TestMethod]
    public Task WindowUndo_WhileTypingOnTheSlide_UndoesTheTyping() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var designer = window.GetVisualDescendants().OfType<CustomSlideDesigner>().First();
            FirstBox(block, 0).X = 300;
            designer.BeginEdit(FirstBox(block, 0), selectAll: true);
            UiTestHelpers.Settle();
            window.KeyTextInput("typed");
            UiTestHelpers.Settle();

            window.Click(window.FindByText<Button>("Undo")!);

            Assert.IsFalse(designer.IsEditing);
            Assert.AreEqual("Line 1", FirstBox(block, 0).Text);
            Assert.AreEqual(300, FirstBox(block, 0).X, "undo skipped the typing and took the step before it");
            window.Close();
        }));

    // two slides, slide 2's box moved in its own editor, slide 1 shown
    private static SlideBlockEditorWindow EditedSecondSlide(string dir, out SlideBlockItem block)
    {
        block = TwoSlideBlock(dir);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        MediaGroupItemEditor.SelectItemIn(window, 1);
        UiTestHelpers.Settle();
        FirstBox(block, 1).X = 300;
        MediaGroupItemEditor.SelectItemIn(window, 0);
        UiTestHelpers.Settle();
        return window;
    }

    private static void PressCtrl(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.Control);
        UiTestHelpers.Settle();
    }

    private static CustomSlideEditor ShownEditor(Window window) =>
        window.GetVisualDescendants().OfType<CustomSlideEditor>().Single();

    [TestMethod]
    public Task Undo_ShowsTheSlideItChanged() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var window = EditedSecondSlide(dir, out var block);

            window.Click(window.FindByText<Button>("Undo")!);
            UiTestHelpers.Settle();

            Assert.AreEqual(1, Strip(window).SelectedIndex);
            Assert.AreEqual(20, FirstBox(block, 1).X);
            // a second Ctrl+Z / Ctrl+Y must still reach the window from the newly shown slide
            PressCtrl(window, PhysicalKey.Y);
            Assert.AreEqual(300, FirstBox(block, 1).X);
            window.Close();
        }));

    // the button belongs to the editor that the selection change throws away
    [TestMethod]
    public Task SlideToolbarUndo_ShowsTheSlideItChanged_AndKeysStillWork() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var window = EditedSecondSlide(dir, out var block);
            var editor = ShownEditor(window);
            var undo = editor.GetVisualDescendants().OfType<CustomSlideToolbar>().Single()
                .FindControl<Button>("UndoButton")!;

            window.Click(undo);
            UiTestHelpers.Settle();

            Assert.AreEqual(1, Strip(window).SelectedIndex);
            Assert.AreEqual(20, FirstBox(block, 1).X);
            Assert.AreNotSame(editor, ShownEditor(window), "the editor was not rebuilt: this test proves nothing");
            PressCtrl(window, PhysicalKey.Y);
            Assert.AreEqual(300, FirstBox(block, 1).X, "Ctrl+Y was lost");
            PressCtrl(window, PhysicalKey.Z);
            Assert.AreEqual(20, FirstBox(block, 1).X, "Ctrl+Z was lost");
            window.Close();
        }));

    // Ctrl+Z pressed on the canvas is handled by the slide editor itself, which the step then replaces
    [TestMethod]
    public Task CtrlZ_OnTheCanvas_ShowsTheSlideItChanged_AndKeysStillWork() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var window = EditedSecondSlide(dir, out var block);
            var editor = ShownEditor(window);
            var zoom = editor.GetVisualDescendants().OfType<Avalonia.Controls.PanAndZoom.ZoomBorder>().Single();
            zoom.Focus();
            Assert.IsTrue(zoom.IsFocused, "the canvas did not take focus");

            PressCtrl(window, PhysicalKey.Z);

            Assert.AreEqual(1, Strip(window).SelectedIndex);
            Assert.AreEqual(20, FirstBox(block, 1).X);
            Assert.AreNotSame(editor, ShownEditor(window), "the editor was not rebuilt: this test proves nothing");
            PressCtrl(window, PhysicalKey.Y);
            Assert.AreEqual(300, FirstBox(block, 1).X, "Ctrl+Y was lost");
            PressCtrl(window, PhysicalKey.Z);
            Assert.AreEqual(20, FirstBox(block, 1).X, "Ctrl+Z was lost");
            window.Close();
        }));

    // the step removes the shown slide and the focused canvas with it
    [TestMethod]
    public Task CtrlZ_ThatRemovesTheShownSlide_KeepsTheKeysWorking() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            GroupSlideEdits.Insert(vm.Editing, 2,
                new MediaGroupItem.SlideItem { SlideData = new CustomSlide() }, "Add Custom Slide", regenerate: false);
            UiTestHelpers.Settle();
            MediaGroupItemEditor.SelectItemIn(window, 2);
            UiTestHelpers.Settle();
            window.GetVisualDescendants().OfType<Avalonia.Controls.PanAndZoom.ZoomBorder>().Single().Focus();

            PressCtrl(window, PhysicalKey.Z);

            Assert.AreEqual(2, block.Items.Count);
            Assert.AreEqual(1, Strip(window).SelectedIndex);
            PressCtrl(window, PhysicalKey.Y);
            Assert.AreEqual(3, block.Items.Count, "Ctrl+Y was lost");
            Assert.AreEqual(2, Strip(window).SelectedIndex);
            window.Close();
        }));

    [TestMethod]
    [DataRow(0, DisplayName = "the first slide")]
    [DataRow(1, DisplayName = "a middle slide")]
    [DataRow(2, DisplayName = "the last slide")]
    public Task RemovingTheShownSlide_ShowsItsNeighbour_AndKeysStillWork(int removed) => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            GroupSlideEdits.Insert(vm.Editing, 2,
                new MediaGroupItem.SlideItem { SlideData = new CustomSlide() }, "Add Custom Slide", regenerate: false);
            UiTestHelpers.Settle();
            MediaGroupItemEditor.SelectItemIn(window, removed);
            UiTestHelpers.Settle();

            var delete = OpenSlideMenu(window, removed).Items.OfType<MenuItem>()
                .Single(m => Equals(m.Header, "Remove"));
            delete.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.AreEqual(2, block.Items.Count);
            Assert.AreEqual(Math.Min(removed, 1), Strip(window).SelectedIndex, "nothing is shown");
            PressCtrl(window, PhysicalKey.Z);
            Assert.AreEqual(3, block.Items.Count, "Ctrl+Z was lost");
            window.Close();
        }));

    // Undo or redo in the middle of a drag would take another slide's step; the window would then switch to that
    // slide, which ends the drag and records it on top, losing the step for good.
    [TestMethod]
    [DataRow(false, PhysicalKey.Z, DisplayName = "Ctrl+Z, focus where the press left it")]
    [DataRow(true, PhysicalKey.Z, DisplayName = "Ctrl+Z, focus on the slide list")]
    [DataRow(false, PhysicalKey.Y, DisplayName = "Ctrl+Y, focus where the press left it")]
    [DataRow(true, PhysicalKey.Y, DisplayName = "Ctrl+Y, focus on the slide list")]
    public Task UndoKeys_DuringADrag_DoNothing(bool focusStrip, PhysicalKey key) => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var window = EditedSecondSlide(dir, out var block);
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            // something to redo, on the other slide
            if (key == PhysicalKey.Y)
            {
                vm.UndoStack.Undo();
                UiTestHelpers.Settle();
                MediaGroupItemEditor.SelectItemIn(window, 0);
                UiTestHelpers.Settle();
            }

            var box = FirstBox(block, 0);
            var from = StartDrag(window, box, focusStrip);
            var dragged = (box.X, box.Y);
            Assert.AreNotEqual((20, 20), dragged, "the drag did not move the box: this test proves nothing");
            var editor = ShownEditor(window);
            var otherSlide = FirstBox(block, 1).X;

            PressCtrl(window, key);

            Assert.AreEqual(0, Strip(window).SelectedIndex, "the window switched slide under the drag");
            Assert.AreSame(editor, ShownEditor(window));
            Assert.AreEqual(otherSlide, FirstBox(block, 1).X, "a step of the other slide was taken");
            Assert.AreEqual(dragged, (box.X, box.Y));

            window.MouseUp(from, MouseButton.Left);
            UiTestHelpers.Settle();

            // the drag is an ordinary step, on top of the other slide's edit
            vm.UndoStack.Undo();
            Assert.AreEqual((20, 20), (box.X, box.Y));
            if (key == PhysicalKey.Z)
            {
                Assert.AreEqual(300, FirstBox(block, 1).X);
                vm.UndoStack.Undo();
                Assert.AreEqual(20, FirstBox(block, 1).X);
            }

            window.Close();
        }));

    // a second pointer (touch, pen) can press a button while the first is still dragging
    [TestMethod]
    public Task UndoButtons_DuringADrag_DoNothing() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var window = EditedSecondSlide(dir, out var block);
            var box = FirstBox(block, 0);
            var from = StartDrag(window, box, focusStrip: false);
            var editor = ShownEditor(window);
            var toolbarUndo = editor.GetVisualDescendants().OfType<CustomSlideToolbar>().Single()
                .FindControl<Button>("UndoButton")!;

            // raised directly: the headless mouse is the pointer that is dragging
            foreach (var button in new[] { window.FindByText<Button>("Undo")!, toolbarUndo })
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            UiTestHelpers.Settle();

            Assert.AreEqual(0, Strip(window).SelectedIndex);
            Assert.AreEqual(300, FirstBox(block, 1).X, "a step of the other slide was taken");
            window.MouseUp(from, MouseButton.Left);
            window.Close();
        }));

    // selects the box on the shown slide, then presses on it and moves, leaving the button down
    private static Avalonia.Point StartDrag(Window window, TextElement box, bool focusStrip)
    {
        var proxy = window.GetVisualDescendants().OfType<CustomSlideDesigner>().Single()
            .GetVisualDescendants().OfType<Border>().First(b => ReferenceEquals(b.DataContext, box));
        window.Click(proxy);
        if (focusStrip) Assert.IsTrue(Strip(window).ContainerFromIndex(0)!.Focus());
        var start = proxy.CentreIn(window);
        // not within the double-click time of the selecting click, which would open the text box instead
        start = start.WithX(start.X + 12);
        var end = new Avalonia.Point(start.X + 40, start.Y + 30);
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(new Avalonia.Point(start.X + 20, start.Y + 15), RawInputModifiers.LeftMouseButton);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        UiTestHelpers.Settle();
        return end;
    }

    [TestMethod]
    public Task Undo_OfAChangeToEverySlide_StaysOnTheShownSlide() => HeadlessSession.Run(() =>
        WithThemes((dir, theme) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var slides = block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToList();
            window.ApplyTheme(theme, ThemeLayoutKind.Slide, slides);
            UiTestHelpers.Settle();
            MediaGroupItemEditor.SelectItemIn(window, 1);
            UiTestHelpers.Settle();

            window.Click(window.FindByText<Button>("Undo")!);
            UiTestHelpers.Settle();

            Assert.IsFalse(Moved(block, 0) || Moved(block, 1));
            Assert.AreEqual(1, Strip(window).SelectedIndex);
            window.Click(window.FindByText<Button>("Redo")!);
            UiTestHelpers.Settle();
            Assert.AreEqual(1, Strip(window).SelectedIndex);
            window.Close();
        }));

    private static ListBox Strip(Window window) =>window.GetVisualDescendants().OfType<MediaGroupItemEditor>().First()
        .FindControl<ListBox>("Thumbstrip")!;

    // the menu lives in a popup: everything in it is reached and clicked there
    private static ContextMenu OpenSlideMenu(Window window, int index)
    {
        var item = (ListBoxItem)Strip(window).ContainerFromIndex(index)!;
        window.RightClick(item);
        var menu = item.ContextMenu!;
        Assert.IsTrue(menu.IsOpen, "a right-click did not open the slide menu");
        return menu;
    }

    private static MenuItem? ApplyLayoutItem(ContextMenu menu) =>
        menu.Items.OfType<MenuItem>().SingleOrDefault(m => Equals(m.Header, "Apply layout"));

    private static bool OnScreen(Control item) =>
        TopLevel.GetTopLevel(item) != null && item.IsEffectivelyVisible && item.Bounds is { Width: > 0, Height: > 0 };

    private static List<Control> OpenSubMenu(MenuItem parent)
    {
        parent.ClickInPopup();
        Assert.IsTrue(parent.IsSubMenuOpen, $"'{parent.Header}' did not open a submenu");
        var children = Enumerable.Range(0, parent.ItemCount).Select(parent.ContainerFromIndex).ToList();
        Assert.IsTrue(children.Count > 0 && children.All(c => c != null && OnScreen(c)),
            $"the submenu of '{parent.Header}' does not show its items");
        return children.Select(c => c!).ToList();
    }

    private static MenuItem Named(IEnumerable<MenuItem> items, string header) =>
        items.Single(m => Equals(m.Header, header));

    private static void PickLayout(Window window, int slide, string theme, string layout)
    {
        var apply = ApplyLayoutItem(OpenSlideMenu(window, slide))!;
        Assert.IsTrue(OnScreen(apply), "Apply layout is not shown");
        Layout(OpenSubMenu(apply), theme, layout).ClickInPopup();
        UiTestHelpers.Settle();
    }

    // "Apply layout" is one grid: a heading per theme, then a preview per layout of it
    private static string Heading(Control item) => (string)item.Tag!;

    private static string Caption(MenuItem tile) => ((Panel)tile.Header!).Children.OfType<TextBlock>().Single().Text!;

    private static List<(string Theme, MenuItem Tile)> Tiles(IEnumerable<Control> items)
    {
        var tiles = new List<(string, MenuItem)>();
        var theme = "";
        foreach (var item in items)
            if (item.Classes.Contains("layoutHeading")) theme = Heading(item);
            else tiles.Add((theme, (MenuItem)item));
        return tiles;
    }

    private static MenuItem Layout(IEnumerable<Control> items, string theme, string layout) =>
        Tiles(items).Single(t => t.Theme == theme && Caption(t.Tile) == layout).Tile;

    private static string[] Layouts(IEnumerable<Control> items, string theme) =>
        Tiles(items).Where(t => t.Theme == theme).Select(t => Caption(t.Tile)).ToArray();

    private static CustomSlide Slide(SlideBlockItem block, int index) =>
        ((MediaGroupItem.SlideItem)block.Items[index]).SlideData;

    [TestMethod]
    public Task ApplyLayout_FromASlidesMenu_ChangesOnlyThatSlide() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            var status = window.FindControl<TextBlock>("ApplyStatus")!;

            var menu = OpenSlideMenu(window, 1);
            Assert.AreSame(block.Items[1], menu.DataContext, "the menu is not about the right-clicked slide");
            var apply = ApplyLayoutItem(menu)!;
            var items = OpenSubMenu(apply);
            var names = items.Where(i => i.Classes.Contains("layoutHeading")).Select(Heading).ToList();
            CollectionAssert.IsSubsetOf(new[] { "Lower band", "Hymns", "Readings" }, names);
            Assert.IsTrue(names.IndexOf("Lower band") < names.IndexOf("Hymns"), "themes are in group order");
            Assert.IsTrue(names.IndexOf("Hymns") < names.IndexOf("Readings"));
            CollectionAssert.AreEqual(new[] { "Slide" }, Layouts(items, "Lower band"));
            CollectionAssert.AreEqual(new[] { "Song title", "Stanza" }, Layouts(items, "Hymns"));

            var title = Layout(items, "Hymns", "Song title");
            var stanza = Layout(items, "Hymns", "Stanza");
            var pictures = new[] { title, stanza }
                .Select(t => t.GetVisualDescendants().OfType<ThemePreviewImage>().Single().Source).ToList();
            Assert.IsTrue(pictures.All(p => p != null), "a layout has no preview");
            Assert.AreNotSame(pictures[0], pictures[1], "both layouts show one picture");
            Assert.AreEqual(title.Bounds.Y, stanza.Bounds.Y, "a theme's layouts are not side by side");
            Assert.IsTrue(stanza.Bounds.X >= title.Bounds.Right, "the tiles overlap");
            window.Screenshot("slide-block-apply-layout-menu");

            title.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.IsFalse(menu.IsOpen, "the menu stayed open");
            Assert.AreEqual("Applied to 1 slide", status.Text);
            var changed = Slide(block, 1).SlideElements.OfType<TextElement>().ToList();
            Assert.AreEqual("Line 2", changed.Single(t => t.Role == TextRole.Title).Text);
            Assert.IsTrue(changed.Single(t => t.Role == TextRole.Copyright).FromTheme);
            var untouched = Slide(block, 0).SlideElements.OfType<TextElement>().Single();
            Assert.AreEqual((TextRole.None, 20, 20), (untouched.Role, untouched.X, untouched.Y));
            LetSlidesRender();
            window.Screenshot("slide-block-apply-layout-applied");

            // straight after applying, without clicking anywhere
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            UiTestHelpers.Settle();
            var restored = Slide(block, 1).SlideElements.OfType<TextElement>().Single();
            Assert.AreEqual((TextRole.None, 20, 20), (restored.Role, restored.X, restored.Y),
                "Ctrl+Z did not undo the apply");
            Assert.IsFalse(vm.UndoStack.CanUndo);

            // the menu is rebuilt, not added to, the next time
            PickLayout(window, 0, "Lower band", "Slide");
            Assert.IsTrue(Moved(block, 0));
            Assert.IsFalse(Moved(block, 1));
            window.Close();
        }));

    [TestMethod]
    public Task ApplyLayout_CanBePickedWithTheKeyboard() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            var menu = OpenSlideMenu(window, 0);
            var apply = ApplyLayoutItem(menu)!;
            var items = OpenSubMenu(apply);
            apply.IsSubMenuOpen = false;
            apply.IsSelected = true;
            apply.Focus();
            var root = TopLevel.GetTopLevel(apply)!;
            foreach (var key in new[] { PhysicalKey.ArrowRight, PhysicalKey.Enter })
            {
                root.KeyPressQwerty(key, RawInputModifiers.None);
                UiTestHelpers.Settle();
            }

            Assert.IsFalse(menu.IsOpen, "nothing was picked; selected: " +
                string.Join(", ", items.OfType<MenuItem>().Where(i => i.IsSelected).Select(i => i.Tag)));
            Assert.AreEqual(2, block.Items.Count, "another menu item ran");
            Assert.IsTrue(Moved(block, 0), "the first layout was not applied");
            window.Close();
        }));

    [TestMethod]
    public Task ApplyTheme_CanBePickedWithTheKeyboard() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            var button = OpenThemeList(window);
            var root = TopLevel.GetTopLevel(ThemeTiles(button)[0].Tile)!;
            foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.Enter })
            {
                root.KeyPressQwerty(key, RawInputModifiers.None);
                UiTestHelpers.Settle();
            }

            Assert.IsFalse(button.Flyout!.IsOpen, "nothing was picked");
            Assert.AreEqual("Applied to 2 slides", window.FindControl<TextBlock>("ApplyStatus")!.Text);
            window.Close();
        }));

    [TestMethod]
    public Task ApplyLayout_IsHiddenOnAMediaSlide() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = Path.Combine(dir, "photo.png") });
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            var menu = OpenSlideMenu(window, 2);
            Assert.IsFalse(ApplyLayoutItem(menu)!.IsVisible, "a media slide has no layout to apply");
            menu.Close();

            menu = OpenSlideMenu(window, 0);
            Assert.IsTrue(ApplyLayoutItem(menu)!.IsVisible, "hidden for good after a media slide");
            menu.Close();
            window.Close();
        }));

    // a playlist's own media group: two slides of one box each, in its editor window
    private static void InGroupEditor(
        Action<GenericContentEditorWindow, MediaGroupItemInstance, CustomSlide[]> body)
    {
        var playlist = Globals.Instance.MainViewModel!.Playlist;
        var group = new MediaGroupItemInstance(playlist) { Title = "G" };
        var slides = new[] { "one", "two" }.Select(text =>
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = text, X = 20, Y = 20, Width = 600, Height = 200 });
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            return slide;
        }).ToArray();
        playlist.Items.Add(group);
        var window = new GenericContentEditorWindow { DataContext = group };
        window.Show();
        UiTestHelpers.Settle();
        playlist.UndoStack.Clear();
        try
        {
            body(window, group, slides);
        }
        finally
        {
            window.Close();
            playlist.Items.Remove(group);
            playlist.UndoStack.Clear();
            UiTestHelpers.Settle();
        }
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.Control);
        UiTestHelpers.Settle();
    }

    [TestMethod]
    public Task ApplyLayout_InAPlaylistGroupEditor_IsOneStepThatCtrlZUndoes() => HeadlessSession.Run(() =>
        WithThemes((_, _) => InGroupEditor((window, group, slides) =>
        {
            var playlist = Globals.Instance.MainViewModel!.Playlist;
            var untouched = SlideSnapshot.Of(slides[0]);

            // an earlier edit of the slide, which the apply must not lose from the history
            MediaGroupItemEditor.SelectItemIn(window, 1);
            UiTestHelpers.Settle();
            var history = CustomSlideEditHistories.Get(window, slides[1]);
            var original = SlideSnapshot.Of(slides[1]);
            slides[1].SlideElements.OfType<TextElement>().Single().Text = "typed";
            var typed = SlideSnapshot.Of(slides[1]);
            MediaGroupItemEditor.SelectItemIn(window, 0);
            UiTestHelpers.Settle();

            PickLayout(window, 1, "Lower band", "Slide");
            var applied = SlideSnapshot.Of(slides[1]);
            Assert.AreNotEqual(typed, applied, "the layout was not applied");
            Assert.AreEqual(untouched, SlideSnapshot.Of(slides[0]));
            Assert.AreEqual(1, Strip(window).SelectedIndex, "the slide applied to is not the one shown");
            Assert.IsFalse(playlist.UndoStack.CanUndo, "the step is in two histories");
            LetSlidesRender();
            window.Screenshot("group-editor-apply-layout-applied");

            // straight after applying, without clicking anywhere
            Press(window, PhysicalKey.Z);
            Assert.AreEqual(typed, SlideSnapshot.Of(slides[1]), "Ctrl+Z did not undo the apply");
            Press(window, PhysicalKey.Y);
            Assert.AreEqual(applied, SlideSnapshot.Of(slides[1]), "Ctrl+Y did not redo it");

            Assert.IsTrue(history.Stack.Undo());
            Assert.IsTrue(history.Stack.Undo());
            Assert.AreEqual(original, SlideSnapshot.Of(slides[1]));
            Assert.IsFalse(history.Stack.CanUndo, "the apply is more than one step");
        })));

    [TestMethod]
    public Task ApplyLayout_InAPlaylistGroupEditor_CanBeUndoneFromTheToolbar() => HeadlessSession.Run(() =>
        WithThemes((_, _) => InGroupEditor((window, _, slides) =>
        {
            var before = SlideSnapshot.Of(slides[0]);
            PickLayout(window, 0, "Lower band", "Slide");
            Assert.AreNotEqual(before, SlideSnapshot.Of(slides[0]));

            window.Click(window.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "UndoButton"));
            UiTestHelpers.Settle();
            Assert.AreEqual(before, SlideSnapshot.Of(slides[0]));
        })));

    // Nothing in this window replaces the slide list today (the group editor's Import is hidden for a block). If
    // something ever does, the history is about slides that are gone: undo would appear to do nothing.
    [TestMethod]
    public Task UndoButtons_SayWhatTheyWouldUndo() => HeadlessSession.Run(() =>
        WithThemes((dir, _) =>
        {
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            var undo = window.FindByText<Button>("Undo")!;
            var redo = window.FindByText<Button>("Redo")!;
            Assert.AreEqual("Undo (Ctrl+Z)", ToolTip.GetTip(undo));
            Assert.AreEqual("Redo (Ctrl+Y)", ToolTip.GetTip(redo));

            GroupSlideEdits.RemoveAt(vm.Editing, 1, "Delete Slide", regenerate: false);
            UiTestHelpers.Settle();
            Assert.AreEqual("Undo Delete Slide (Ctrl+Z)", ToolTip.GetTip(undo));
            vm.UndoStack.Undo();
            Assert.AreEqual("Redo Delete Slide (Ctrl+Y)", ToolTip.GetTip(redo));
            window.Close();
        }));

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

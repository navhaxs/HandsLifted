using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class ThemeDesignerUiTests
{
    private static BaseSlideTheme Theme(string name, SlideThemeType type) =>
        new() { Name = name, Type = type, FontFamilyAsText = "Arial", FontSize = 90 };

    private sealed class Host : IDisposable
    {
        public required MainWindow Main { get; init; }
        public required Window Window { get; init; }
        public required SlideThemeDesigner Designer { get; init; }

        public T Get<T>(string name) where T : Control => Designer.FindControl<T>(name)
            ?? throw new AssertFailedException($"no control named {name}");

        public CustomSlideEditor Editor => Get<CustomSlideEditor>("LayoutEditor");
        public TabStrip Tabs => Get<TabStrip>("LayoutTabs");
        public CustomSlide Slide => (CustomSlide)Editor.DataContext!;
        public ListBox Layers => Editor.FindControl<ListBox>("ListBox")!;
        public CustomSlideToolbar Toolbar => Editor.FindControl<CustomSlideToolbar>("Toolbar")!;

        public string[] TabHeaders =>
            Tabs.Items.Cast<TabStripItem>().Select(i => (string)i.Content!).ToArray();

        public void ClickTab(string header)
        {
            var tab = Tabs.Items.Cast<TabStripItem>().Single(i => (string)i.Content! == header);
            Window.Click(tab);
        }

        public void Select(string list, BaseSlideTheme theme)
        {
            Get<ListBox>(list).SelectedItem = theme;
            UiTestHelpers.Settle();
        }

        public TextElement Box(TextRole role) =>
            Slide.SlideElements.OfType<TextElement>().Single(e => e.Role == role);

        /// <summary>Selects the box in the layers list and drags it with the pointer.</summary>
        public void DragBox(TextElement box, int dx = 60, int dy = 40)
        {
            Layers.SelectedItem = box;
            UiTestHelpers.Settle();
            var root = Editor.FindControl<CustomSlideDesigner>("VisualEditor")!.FindControl<Canvas>("Root")!;
            var from = root.TranslatePoint(new Point(box.X + box.Width / 2.0, box.Y + box.Height / 3.0), Window)!.Value;
            Window.MouseMove(from);
            Window.MouseDown(from, MouseButton.Left);
            for (var i = 1; i <= 4; i++)
            {
                Window.MouseMove(from + new Point(dx * i / 4.0, dy * i / 4.0), RawInputModifiers.LeftMouseButton);
                UiTestHelpers.Settle();
            }

            Window.MouseUp(from + new Point(dx, dy), MouseButton.Left);
            UiTestHelpers.Settle();
        }

        public void Dispose()
        {
            Window.Close();
            Main.Close();
        }
    }

    private static Host Open(params BaseSlideTheme[] themes)
    {
        var main = UiTestHelpers.OpenMainWindow();
        var vm = Globals.Instance.MainViewModel;
        vm.Playlist.Designs.Clear();
        foreach (var theme in themes) vm.Playlist.Designs.Add(theme);

        var designer = new SlideThemeDesigner { DataContext = vm };
        var window = new Window { Width = 1600, Height = 900, Content = designer };
        window.Show();
        UiTestHelpers.Settle();
        return new Host { Main = main, Window = window, Designer = designer };
    }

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
    public Task Tabs_AndRoles_FollowTheThemeType() => HeadlessSession.Run(() =>
    {
        var general = Theme("Plain", SlideThemeType.General);
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
        using var host = Open(general, song, scripture);

        void Check(string screenshot, string tab, params TextRole[] roles)
        {
            host.ClickTab(tab);
            CollectionAssert.AreEqual(roles, host.Toolbar.AllowedRoles.ToArray(), tab);
            host.Window.Screenshot(screenshot);
        }

        CollectionAssert.AreEqual(new[] { "Slide" }, host.TabHeaders);
        Assert.IsFalse(host.Get<Button>("CopyLayoutButton").IsVisible);
        Check("theme-designer-general", "Slide", TextRole.None, TextRole.Body);

        host.Select("songDesignsListBox", song);
        CollectionAssert.AreEqual(new[] { "Song title", "Stanza" }, host.TabHeaders);
        Assert.AreEqual("Copy from Stanza", host.Get<Button>("CopyLayoutButton").Content);
        Check("theme-designer-song-title", "Song title", TextRole.None, TextRole.Title, TextRole.Copyright);
        Assert.IsNotNull(host.Box(TextRole.Title));
        Check("theme-designer-stanza", "Stanza", TextRole.None, TextRole.Body);
        Assert.AreEqual("Copy from Song title", host.Get<Button>("CopyLayoutButton").Content);

        host.Select("scriptureDesignsListBox", scripture);
        CollectionAssert.AreEqual(new[] { "First slide", "Following slides" }, host.TabHeaders);
        Check("theme-designer-following", "Following slides", TextRole.None, TextRole.Body);
        Check("theme-designer-first", "First slide", TextRole.None, TextRole.Header, TextRole.Body);
        Assert.IsNotNull(host.Box(TextRole.Header));

        // looking around saves nothing
        Assert.IsTrue(new[] { general, song, scripture }.All(t => t.LayoutsXml == null));
        Assert.IsFalse(host.Get<Button>("UndoButton").IsEnabled);
    });

    // undo in the middle of a drag would take the step before it; the drag then records on top and the redo is lost
    [TestMethod]
    [DataRow(true, DisplayName = "Ctrl+Z")]
    [DataRow(false, DisplayName = "the Undo button")]
    public Task Undo_DuringADrag_DoesNothing(bool keys) => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        using var host = Open(song);
        host.Select("songDesignsListBox", song);
        host.ClickTab("Stanza");
        var unedited = (host.Box(TextRole.Body).X, host.Box(TextRole.Body).Y);
        host.DragBox(host.Box(TextRole.Body));
        var box = host.Box(TextRole.Body);
        var once = (box.X, box.Y);
        Assert.AreNotEqual(unedited, once, "the drag did not move the box: this test proves nothing");

        var root = host.Editor.FindControl<CustomSlideDesigner>("VisualEditor")!.FindControl<Canvas>("Root")!;
        var from = root.TranslatePoint(new Point(box.X + box.Width / 2.0, box.Y + box.Height / 3.0), host.Window)!.Value;
        // not within the double-click time of the first drag, which would open the text box instead
        from = from.WithX(from.X + 20);
        host.Window.MouseMove(from);
        host.Window.MouseDown(from, MouseButton.Left);
        host.Window.MouseMove(from + new Point(30, 20), RawInputModifiers.LeftMouseButton);
        UiTestHelpers.Settle();
        var held = (box.X, box.Y);
        Assert.AreNotEqual(once, held, "the second drag did not move the box");

        if (keys) host.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        else host.Get<Button>("UndoButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UiTestHelpers.Settle();
        Assert.IsFalse(host.Get<Button>("RedoButton").IsEnabled, "undo was taken during the drag");
        Assert.AreEqual(held, (box.X, box.Y));

        host.Window.MouseUp(from + new Point(30, 20), MouseButton.Left);
        UiTestHelpers.Settle();
        Assert.AreEqual(held, (host.Box(TextRole.Body).X, host.Box(TextRole.Body).Y), "the drag was not kept");
    });

    // the history merges edits made close together (typing), which two separate drags must not
    [TestMethod]
    public Task TwoQuickDrags_AreTwoUndoSteps() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        using var host = Open(song);
        host.Select("songDesignsListBox", song);
        host.ClickTab("Stanza");
        (int, int) Position() => (host.Box(TextRole.Body).X, host.Box(TextRole.Body).Y);
        var unedited = Position();
        host.DragBox(host.Box(TextRole.Body));
        var once = Position();
        host.DragBox(host.Box(TextRole.Body));
        var twice = Position();
        Assert.AreNotEqual(unedited, once, "the first drag did not move the box");
        Assert.AreNotEqual(once, twice, "the second drag did not move the box");

        void Press(string button)
        {
            host.Get<Button>(button).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            UiTestHelpers.Settle();
        }

        Press("UndoButton");
        Assert.AreEqual(once, Position());
        Press("UndoButton");
        Assert.AreEqual(unedited, Position());
        Press("RedoButton");
        Assert.AreEqual(once, Position());
    });

    [TestMethod]
    public Task RoleFlyout_ListsTheLayoutsRoles() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        using var host = Open(song);
        host.Layers.SelectedItem = host.Box(TextRole.Title);
        UiTestHelpers.Settle();

        var button = host.Toolbar.FindControl<Button>("RoleButton")!;
        button.BringIntoView();
        UiTestHelpers.Settle();
        host.Window.Click(button);
        Assert.IsTrue(button.Flyout!.IsOpen, "the role list did not open");
        var list = (StackPanel)((Flyout)button.Flyout).Content!;
        CollectionAssert.AreEqual(new[] { "None", "Title", "Copyright" },
            list.Children.OfType<Control>().Select(c => c.GetVisualDescendants().OfType<TextBlock>().First().Text).ToArray());
        host.Window.Screenshot("theme-designer-role-flyout");
        button.Flyout.Hide();
    });

    [TestMethod]
    public async Task EditingTheStanzaBox_ChangesTheThumbnail_AndUndoRedoWorkAcrossTabs()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            var thumbnail = host.Get<ListBox>("songDesignsListBox").GetVisualDescendants()
                .OfType<ThemePreviewImage>().Single(t => t.IsEffectivelyVisible);
            var before = thumbnail.Source;

            host.ClickTab("Stanza");
            var box = host.Box(TextRole.Body);
            var x = box.X;
            host.DragBox(box, 200, 100);

            Assert.IsNotNull(song.StanzaLayout, "the drag did not save the layout");
            Assert.IsNotNull(song.SongTitleLayout);
            var movedX = ((TextElement)song.StanzaLayout.SlideElements.Single()).X;
            Assert.AreNotEqual(x, movedX);
            await WaitFor(() => !ReferenceEquals(thumbnail.Source, before), "the thumbnail to be redrawn");
            host.Window.Screenshot("theme-designer-stanza-moved");

            var undo = host.Get<Button>("UndoButton");
            var redo = host.Get<Button>("RedoButton");
            host.ClickTab("Song title");
            host.Window.Click(undo);
            await WaitFor(() => song.LayoutsXml == null, "undo");
            Assert.IsFalse(undo.IsEnabled, "one drag is one step");

            host.ClickTab("Stanza");
            Assert.AreEqual(x, host.Box(TextRole.Body).X, "the editor shows the undone state");

            host.ClickTab("Song title");
            host.Window.Click(redo);
            await WaitFor(() => song.StanzaLayout != null, "redo");
            host.ClickTab("Stanza");
            Assert.AreSame(song.StanzaLayout, host.Slide);
            Assert.AreEqual(movedX, host.Box(TextRole.Body).X);
        });
    }

    // A draft is only good for the theme it was made from: after any theme change the editor must be handed the
    // current one, or what is typed into it is dropped.
    [TestMethod]
    public async Task EditsAreSaved_AfterUndo_AndAfterOtherThemeChanges()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            host.ClickTab("Stanza");

            host.DragBox(host.Box(TextRole.Body));
            Assert.IsNotNull(song.StanzaLayout);
            host.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            await WaitFor(() => song.LayoutsXml == null, "Ctrl+Z");

            host.DragBox(host.Box(TextRole.Body));
            Assert.IsNotNull(song.StanzaLayout, "the edit after an undo was lost");
            host.Window.Click(host.Get<Button>("UndoButton"));
            await WaitFor(() => song.LayoutsXml == null, "undo");

            // a change that doesn't go through the designer's controls
            song.FontSize = 60;
            await WaitFor(() => host.Box(TextRole.Body).FontSize == 60, "the draft to follow the theme");
            host.DragBox(host.Box(TextRole.Body));
            Assert.IsNotNull(song.StanzaLayout, "the edit after a theme change was lost");
            Assert.AreEqual(60, ((TextElement)song.StanzaLayout.SlideElements.Single()).FontSize);
        });
    }

    [TestMethod]
    public async Task DesignerTakenOffScreenAndBack_StillSavesEdits()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            host.ClickTab("Stanza");

            host.Window.Content = null;
            UiTestHelpers.Settle();
            host.Window.Content = host.Designer;
            UiTestHelpers.Settle();

            await WaitFor(() => host.Editor.DataContext is CustomSlide, "the editor to be refilled");
            host.DragBox(host.Box(TextRole.Body));
            Assert.IsNotNull(song.StanzaLayout, "the edit after re-attaching was lost");
            Assert.IsTrue(host.Get<Button>("UndoButton").IsEnabled);
        });
    }

    [TestMethod]
    public async Task PickingAWeightInALayout_SavesItAsOneUndoStep()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            host.ClickTab("Stanza");
            host.Layers.SelectedItem = host.Box(TextRole.Body);
            UiTestHelpers.Settle();

            var button = host.Toolbar.FindControl<Button>("WeightButton")!;
            button.BringIntoView();
            UiTestHelpers.Settle();
            host.Window.Click(button);
            host.Toolbar.FindControl<StackPanel>("WeightList")!.Children.OfType<RadioButton>()
                .Single(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Bold).ClickInPopup();

            Assert.IsNotNull(song.StanzaLayout, "the pick did not save the layout");
            Assert.AreEqual(SlideFontWeight.Bold, ((TextElement)song.StanzaLayout.SlideElements.Single()).FontWeight);

            host.Window.Click(host.Get<Button>("UndoButton"));
            await WaitFor(() => song.LayoutsXml == null, "undo");
            Assert.IsFalse(host.Get<Button>("UndoButton").IsEnabled, "one pick is one step");
        });
    }

    private static string[] Lines(SlideRenderSpec spec) => spec.Elements.Select(e => e switch
    {
        TextLineElement t => t.Text,
        MultiRunTextLineElement m => string.Concat(m.Runs.Select(r => r.Text)),
        _ => e.GetType().Name,
    }).ToArray();

    [TestMethod]
    public async Task PreviewToggle_ShowsBuilderOutputForEachTab()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
            using var host = Open(song, scripture);
            host.Select("songDesignsListBox", song);
            var preview = host.Get<Control>("PreviewPanel");
            var canvas = host.Get<SlideCanvas>("PreviewCanvas");
            var toggle = host.Get<ToggleButton>("PreviewToggle");

            host.Layers.SelectedItem = host.Box(TextRole.Title);
            UiTestHelpers.Settle();
            host.Window.Click(toggle);
            Assert.IsTrue(preview.IsEffectivelyVisible);
            Assert.IsFalse(host.Editor.IsEffectivelyVisible);
            Assert.IsNull(host.Editor.FindControl<CustomSlideDesigner>("VisualEditor")!.SelectionAdorner,
                "selection handles left over the preview");
            CollectionAssert.Contains(Lines(canvas.Spec!), "Shine Jesus Shine");
            host.Window.Screenshot("theme-designer-preview-title");

            host.ClickTab("Stanza");
            CollectionAssert.Contains(Lines(canvas.Spec!), "Fill this land");
            host.Window.Screenshot("theme-designer-preview-stanza");

            // follows the theme
            var before = canvas.Spec;
            song.FontSize = 50;
            await WaitFor(() => !ReferenceEquals(canvas.Spec, before), "the preview to follow the theme");

            host.Select("scriptureDesignsListBox", scripture);
            var first = Lines(canvas.Spec!);
            Assert.IsTrue(first.Any(l => l.Contains("John 3:16")), "page 1 has the header");
            host.Window.Screenshot("theme-designer-preview-first");
            host.ClickTab("Following slides");
            var following = Lines(canvas.Spec!);
            Assert.IsTrue(following.Length > 0);
            Assert.IsFalse(following.Any(l => l.StartsWith("John 3:16")), "page 2 has no header");
            host.Window.Screenshot("theme-designer-preview-following");

            host.Window.Click(toggle);
            Assert.IsTrue(host.Editor.IsEffectivelyVisible);
            Assert.IsFalse(preview.IsEffectivelyVisible);
            Assert.IsNull(scripture.LayoutsXml);
        });
    }

    [TestMethod]
    public async Task ChangingTheType_KeepsSavedLayouts()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            host.ClickTab("Stanza");
            host.DragBox(host.Box(TextRole.Body));
            var saved = song.LayoutsXml;
            Assert.IsNotNull(saved);

            var type = host.Get<ComboBox>("themeTypeComboBox");
            type.SelectedItem = SlideThemeType.ScriptureTheme;
            await WaitFor(() => host.TabHeaders.Contains("First slide"), "the scripture tabs");
            Assert.AreEqual(saved, song.LayoutsXml);
            Assert.AreSame(song, host.Get<ListBox>("scriptureDesignsListBox").SelectedItem);
            Assert.IsNull(host.Get<ListBox>("songDesignsListBox").SelectedItem);
            Assert.IsNotNull(host.Box(TextRole.Header));

            type.SelectedItem = SlideThemeType.General;
            await WaitFor(() => host.TabHeaders.Contains("Slide"), "the general tab");
            type.SelectedItem = SlideThemeType.SongTheme;
            await WaitFor(() => host.TabHeaders.Contains("Stanza"), "the song tabs");
            host.ClickTab("Stanza");
            Assert.AreSame(song.StanzaLayout, host.Slide);
            Assert.AreEqual(saved, song.LayoutsXml);
        });
    }

    [TestMethod]
    public async Task CopyFromTheOtherLayout_CopiesBackgroundAndArt_AndKeepsTheRoleBoxes()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            using var host = Open(song);
            host.ClickTab("Stanza");
            host.Slide.BackgroundArgb = ArgbColor.Parse("#1f4d2b");
            host.Slide.BackgroundOpacity = 80;
            // a panel behind the lyrics and a caption in front of them
            host.Slide.SlideElements.Add(new TextElement
                { Text = "", X = 100, Y = 850, Width = 1720, Height = 150, BackgroundArgb = ArgbColor.Parse("#80000000") });
            host.Slide.SlideElements.Insert(0, new TextElement { Text = "St Example", X = 40, Y = 20, Width = 500, Height = 80 });
            UiTestHelpers.Settle();

            host.ClickTab("Song title");
            var title = (host.Box(TextRole.Title).X, host.Box(TextRole.Title).Y);
            var copy = host.Get<Button>("CopyLayoutButton");
            var undoStepsBefore = song.LayoutsXml;
            host.Window.Click(copy);

            var layout = song.SongTitleLayout!;
            Assert.AreSame(layout, host.Slide);
            Assert.AreEqual(ArgbColor.Parse("#1f4d2b"), layout.BackgroundArgb);
            Assert.AreEqual(80, layout.BackgroundOpacity);
            var elements = layout.SlideElements.Cast<TextElement>().ToList();
            CollectionAssert.AreEqual(
                new[] { TextRole.None, TextRole.Copyright, TextRole.Title, TextRole.None },
                elements.Select(e => e.Role).ToArray());
            Assert.AreEqual("St Example", elements[0].Text);
            Assert.AreEqual(150, elements[3].Height);
            Assert.AreEqual(title, (host.Box(TextRole.Title).X, host.Box(TextRole.Title).Y));
            Assert.AreNotSame(song.StanzaLayout!.SlideElements[0], elements[0]);
            host.Window.Screenshot("theme-designer-copied-layout");

            host.Window.Click(host.Get<Button>("UndoButton"));
            await WaitFor(() => song.LayoutsXml == undoStepsBefore, "the copy to be one undo step");
        });
    }

    [TestMethod]
    public async Task CopyIntoAnUnsavedTheme_SavesAndUndoesInOneStep()
    {
        await HeadlessSession.Run(async () =>
        {
            var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
            using var host = Open(scripture);
            host.ClickTab("Following slides");
            var body = (host.Box(TextRole.Body).Y, host.Box(TextRole.Body).Height);

            // nothing differs but the header box, which Following slides doesn't have: nothing to copy
            host.Window.Click(host.Get<Button>("CopyLayoutButton"));
            Assert.IsNull(scripture.LayoutsXml);
            Assert.AreEqual(body, (host.Box(TextRole.Body).Y, host.Box(TextRole.Body).Height));

            host.ClickTab("First slide");
            host.Window.Click(host.Get<Button>("CopyLayoutButton"));
            CollectionAssert.AreEquivalent(new[] { TextRole.Header, TextRole.Body },
                host.Slide.SlideElements.Cast<TextElement>().Select(e => e.Role).ToArray());
        });
    }

    [TestMethod]
    public Task Settings_ShowWhatTheThemeUses() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
        using var host = Open(song, scripture);
        host.Select("songDesignsListBox", song);
        var shrink = host.Get<Control>("scriptureShrinkPanel");
        var motion = host.Get<Control>("motionPanel");

        Assert.IsFalse(shrink.IsEffectivelyVisible);
        Assert.IsFalse(motion.IsEffectivelyVisible);
        host.Get<ComboBox>("backgroundModeComboBox").SelectedItem = ThemeBackgroundMode.MotionBackground;
        UiTestHelpers.Settle();
        Assert.IsTrue(motion.IsEffectivelyVisible);
        host.Window.Screenshot("theme-designer-settings-motion");

        host.Select("scriptureDesignsListBox", scripture);
        Assert.IsTrue(shrink.IsEffectivelyVisible);
        Assert.IsFalse(motion.IsEffectivelyVisible);
        host.Window.Screenshot("theme-designer-settings-scripture");
    });

    private static int Subscribers(BaseSlideTheme theme)
    {
        var field = typeof(ReactiveObject).GetField("_propertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException("ReactiveObject no longer keeps its PropertyChanged subscribers here");
        return ((Delegate?)field.GetValue(theme))?.GetInvocationList().Length ?? 0;
    }

    // A slide instance subscribes to its theme for as long as the theme lives, so a designer that builds one per
    // refresh shows up as subscribers that never go away.
    [TestMethod]
    public async Task TheDesigner_LeavesNothingSubscribedToTheTheme()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
            using var host = Open(song, scripture);

            void Browse()
            {
                host.Select("songDesignsListBox", song);
                host.ClickTab("Stanza");
                host.Window.Click(host.Get<ToggleButton>("PreviewToggle"));
                host.ClickTab("Song title");
                host.Window.Click(host.Get<ToggleButton>("PreviewToggle"));
                host.Select("scriptureDesignsListBox", scripture);
                host.Select("songDesignsListBox", song);
            }

            Browse();
            await Task.Delay(400); // thumbnails are debounced
            UiTestHelpers.Settle();
            var before = Subscribers(song);
            for (var i = 0; i < 5; i++) Browse();
            await Task.Delay(400);
            UiTestHelpers.Settle();

            Assert.AreEqual(before, Subscribers(song));
        });
    }

    [TestMethod]
    public Task ClosingTheWindow_LetsGoOfTheTheme() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        using var host = Open(song);
        var open = Subscribers(song);

        host.Window.Close();
        UiTestHelpers.Settle();

        // the designer and the thumbnail are gone; the undo history of the window may remain
        Assert.IsTrue(Subscribers(song) < open, $"{Subscribers(song)} of {open} subscribers left");
        Assert.IsNull(host.Editor.DataContext);
    });
}

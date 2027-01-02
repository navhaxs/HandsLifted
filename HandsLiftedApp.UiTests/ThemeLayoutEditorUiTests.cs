using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The custom slide editor on a theme layout, with real pointer drags.</summary>
[TestClass]
public class ThemeLayoutEditorUiTests
{
    private static BaseSlideTheme SongTheme() =>
        new() { Name = "Worship", Type = SlideThemeType.SongTheme, FontFamilyAsText = "Arial", FontSize = 90 };

    // the designer keeps one per window; a test has a window of its own for it
    private static ThemeEditHistory History(ObservableCollection<BaseSlideTheme> themes) =>
        ThemeEditHistories.Get(new Window(), themes);

    private static (Window Window, CustomSlideEditor Editor, ListBox Layers) Open(CustomSlide slide, ISlideEditHistory history)
    {
        var editor = new CustomSlideEditor { HistoryProvider = _ => history, DataContext = slide };
        var window = new Window { Content = editor, Width = 1600, Height = 900 };
        window.Show();
        UiTestHelpers.Settle();
        return (window, editor, editor.FindControl<ListBox>("ListBox")!);
    }

    // where a slide point is in the window
    private static Point At(Window window, CustomSlideEditor editor, double x, double y) => editor
        .FindControl<CustomSlideDesigner>("VisualEditor")!.FindControl<Canvas>("Root")!
        .TranslatePoint(new Point(x, y), window)!.Value;

    /// <summary>Drags from a slide point by <paramref name="steps"/> moves; returns the slowest and the mean move in ms.</summary>
    private static (double Max, double Mean) Drag(Window window, CustomSlideEditor editor, Point from, int steps)
    {
        var start = At(window, editor, from.X, from.Y);
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        var times = new List<double>();
        for (var i = 1; i <= steps; i++)
        {
            var clock = Stopwatch.StartNew();
            window.MouseMove(start + new Point(i * 3, i * 2), RawInputModifiers.LeftMouseButton);
            UiTestHelpers.Settle();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        window.MouseUp(start + new Point(steps * 3, steps * 2), MouseButton.Left);
        UiTestHelpers.Settle();
        return (times.Max(), times.Average());
    }

    [TestMethod]
    public Task SelectingChangesNothing_ADragIsOneStep_AndUndoGivesTheDraftBack() => HeadlessSession.Run(() =>
    {
        var theme = SongTheme();
        var themes = new ObservableCollection<BaseSlideTheme> { theme };
        var history = History(themes);
        using var drafts = new ThemeLayoutDrafts();
        var draft = drafts.For(theme, ThemeLayoutKind.SongTitle);
        var (window, editor, layers) = Open(draft, history);

        foreach (var element in draft.SlideElements.Reverse())
        {
            layers.SelectedItem = element;
            UiTestHelpers.Settle();
        }

        Assert.IsNull(theme.LayoutsXml, "looking at a layout saved it");
        Assert.IsFalse(history.Stack.CanUndo);

        // the title box is the frontmost: selected last
        var title = draft.SlideElements.OfType<TextElement>().Single(e => e.Role == TextRole.Title);
        layers.SelectedItem = title;
        UiTestHelpers.Settle();
        var before = (title.X, title.Y);
        Drag(window, editor, new Point(title.X + title.Width / 2.0, title.Y + 200), 20);

        Assert.AreNotEqual(before, (title.X, title.Y), "the drag did not move the box");
        Assert.AreSame(draft, theme.SongTitleLayout);
        Assert.IsNotNull(theme.StanzaLayout);
        window.Screenshot("theme-layout-editor");

        history.Stack.Undo();
        UiTestHelpers.Settle();
        Assert.IsNull(theme.LayoutsXml);
        Assert.IsFalse(history.Stack.CanUndo, "one drag must be one step");

        // what the designer does after an undo: hand the editor what For returns now
        var fresh = drafts.For(theme, ThemeLayoutKind.SongTitle);
        Assert.AreNotSame(draft, fresh);
        editor.DataContext = fresh;
        UiTestHelpers.Settle();
        Assert.AreSame(fresh.SlideElements, layers.ItemsSource);
        window.Close();
    });

    [TestMethod]
    public Task UndoOfASavedLayout_LeavesTheEditorOnTheSameSlideWithItsNewElements() => HeadlessSession.Run(() =>
    {
        var theme = SongTheme();
        theme.StanzaLayout = new ThemeLayoutDrafts().For(theme, ThemeLayoutKind.Stanza);
        var history = History(new ObservableCollection<BaseSlideTheme> { theme });
        var layout = theme.StanzaLayout;
        var (window, editor, layers) = Open(layout, history);
        var body = (TextElement)layout.SlideElements.Single();
        var designer = editor.FindControl<CustomSlideDesigner>("VisualEditor")!;
        layers.SelectedItem = body;
        UiTestHelpers.Settle();

        Drag(window, editor, new Point(960, 500), 10);
        history.Stack.Undo(); // CopyFrom: same CustomSlide, all its elements replaced
        UiTestHelpers.Settle();

        Assert.AreSame(layout, theme.StanzaLayout);
        var replaced = (TextElement)layout.SlideElements.Single();
        Assert.AreNotSame(body, replaced);
        Assert.AreEqual(50, replaced.X);
        Assert.IsNull(layers.SelectedItem);
        Assert.IsNull(designer.SelectionAdorner);

        layers.SelectedItem = replaced;
        UiTestHelpers.Settle();
        Drag(window, editor, new Point(960, 500), 10);
        Assert.AreNotEqual(50, replaced.X);
        window.Close();
    });

    // A theme recorder comparison costs milliseconds per large theme; a drag must not pay it on every pointer move.
    [TestMethod]
    public Task DraggingInALargeThemeLayout_IsNotSluggish() => HeadlessSession.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "ThemeDrag_" + Guid.NewGuid().ToString("N"));
        using var library = new SlideThemeLibrary(() => null);
        library.Initialize(folder, null);
        try
        {
            for (var t = 0; t < 10; t++)
            {
                var other = SongTheme();
                other.Name = "Theme " + t;
                CustomSlide Large(ThemeLayoutKind kind)
                {
                    var slide = ThemeLayoutDrafts.FromSnapshot(ThemeLayouts.Resolve(other.ToSnapshot(), kind));
                    for (var i = 0; i < 40; i++)
                        slide.SlideElements.Add(new TextElement { Text = "fixed text " + i, X = 0, Y = 1000, Width = 100, Height = 40 });
                    return slide;
                }

                other.SetLayouts(null, Large(ThemeLayoutKind.SongTitle), Large(ThemeLayoutKind.Stanza), null, null);
                library.Themes.Add(other);
            }

            var theme = library.Themes[0];
            var history = History(library.Themes);
            var layout = theme.StanzaLayout!;
            var body = layout.SlideElements.OfType<TextElement>().Single(e => e.Role == TextRole.Body);
            var (window, editor, layers) = Open(layout, history);
            layers.SelectedItem = body;
            UiTestHelpers.Settle();

            var x = body.X;
            var (max, mean) = Drag(window, editor, new Point(960, 500), 60);
            Console.WriteLine($"drag move, batched: mean {mean:0.0} ms, max {max:0.0} ms");

            // the same number of moves with a comparison at each, as without a batch
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 60; i++) body.X += 1;
            var unbatched = clock.Elapsed.TotalMilliseconds / 60;
            Console.WriteLine($"one unbatched property change: {unbatched:0.0} ms");

            Assert.AreNotEqual(x, body.X);
            Assert.IsTrue(mean < 30, $"mean move {mean:0.0} ms");
            window.Close();
        }
        finally
        {
            library.Dispose();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    });
}

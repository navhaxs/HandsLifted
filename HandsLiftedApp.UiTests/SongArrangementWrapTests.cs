using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.UiTests.Support;
using HandsLiftedApp.ViewModels.Editor;

namespace HandsLiftedApp.UiTests;

/// <summary>The arrangement pill strip when it wraps onto a second row.</summary>
[TestClass]
public class SongArrangementWrapTests
{
    /// <summary>
    /// The first pill's "+" (Before) and the last pill's "+" (After) reach into the strip's padding.
    /// The ItemsControl clips to its bounds, so they must sit fully inside it or the hover button is cut off.
    /// </summary>
    [TestMethod]
    public async Task FirstAndLastHoverButtons_AreNotClipped()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = new ExampleSongItemInstance();
            var control = new SongArrangementControl { DataContext = song };
            var window = new Window { Width = 520, Height = 120, Content = control };
            window.Show();
            var items = control.FindControl<ItemsControl>("PART_ArrangementTokens")!;
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (items.GetVisualDescendants().OfType<DockPanel>().All(d => d.Name != "PART_Container") && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                await Task.Delay(20);
            }
            UiTestHelpers.Settle();

            Rect R(Control c) => new Rect(c.TranslatePoint(new Point(0, 0), window)!.Value, c.Bounds.Size);
            var buttons = items.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("HoverInsertButton")).ToList();
            var after = buttons.Single(b => b.Classes.Contains("AfterButton") && b.IsVisible);
            var firstBefore = buttons.First(b => b.Classes.Contains("BeforeButton"));
            var clip = R(items);

            window.MouseMove(after.CentreIn(window));
            UiTestHelpers.Settle();
            window.Screenshot("arrangement-afterbutton");

            Assert.IsTrue(R(after).Right <= clip.Right + 0.5, $"last hover button {R(after)} is cut off by the strip {clip}");
            Assert.IsTrue(R(firstBefore).Left >= clip.Left - 0.5, $"first hover button {R(firstBefore)} is cut off by the strip {clip}");
        });
    }

    [TestMethod]
    public async Task WrappedRowsShareOneLeftEdge()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = new ExampleSongItemInstance();
            var ids = song.Stanzas.Select(s => s.Id).ToList();
            // Plenty of pills so a narrow window wraps to several rows.
            for (var i = 0; i < 10; i++) song.Arrangement.Add(ids[i % ids.Count]);

            var control = new SongArrangementControl { DataContext = song };
            var window = new Window { Width = 420, Height = 200, Content = control };
            window.Show();
            UiTestHelpers.Settle();

            var items = control.FindControl<ItemsControl>("PART_ArrangementTokens")!;
            List<ContentPresenter> Pills() => items.GetVisualDescendants().OfType<ContentPresenter>()
                .Where(p => p.GetVisualParent() is WrapPanel).ToList();

            // The pill list is derived asynchronously: bounded poll, not a single Settle.
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (Pills().Count < 10 && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                await Task.Delay(20);
            }
            UiTestHelpers.Settle();
            window.Screenshot("arrangement-wrapped");
            var presenters = Pills();
            Assert.IsTrue(presenters.Count >= 10, $"pills did not render ({presenters.Count})");

            // Row starts = pills whose Y differs from the previous pill's row.
            // Measure the pill itself (PART_Container), not the presenter: the old per-pill margin lived inside the presenter.
            var tops = presenters
                .Select(p => p.GetVisualDescendants().OfType<DockPanel>().First(d => d.Name == "PART_Container"))
                .Select(d => d.TranslatePoint(new Point(0, 0), window)!.Value).ToList();
            var rowStarts = tops.Where((t, i) => i == 0 || t.X < tops[i - 1].X).ToList();
            Assert.IsTrue(rowStarts.Count >= 2, "arrangement did not wrap - widen the test list");
            foreach (var start in rowStarts)
                Assert.AreEqual(rowStarts[0].X, start.X, 0.5, "a wrapped row does not start at the first row's left edge");
        });
    }
}

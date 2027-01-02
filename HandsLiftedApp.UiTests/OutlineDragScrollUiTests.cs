using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Controls.Navigation;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>Holding a drag on one outline slot for a moment scrolls the slides view there.</summary>
[TestClass]
public class OutlineDragScrollUiTests
{
    private const int Items = 30;

    private sealed record Scene(Window Window, MainViewModel Vm, PlaylistOutlineView Outline, ListBox List,
        ItemsControl Slides, ScrollViewer SlidesScroll);

    private static Scene Open()
    {
        var window = UiTestHelpers.OpenMainWindow();
        var vm = (MainViewModel)window.DataContext!;
        for (var i = 0; i < Items; i++)
            vm.Playlist.Items.Add(new MediaGroupItemInstance(vm.Playlist) { Title = "Item " + i });
        UiTestHelpers.Settle();

        var outline = window.GetVisualDescendants().OfType<PlaylistOutlineView>().First();
        var list = outline.GetVisualDescendants().OfType<ListBox>().First();
        var view = window.GetVisualDescendants().OfType<PlaylistSlidesView>().First();
        var slides = view.FindControl<ItemsControl>("List")!;
        var scroll = slides.FindAncestorOfType<ScrollViewer>()!;
        Assert.IsTrue(scroll.Extent.Height > scroll.Viewport.Height * 2, "slides view too short to scroll");
        return new Scene(window, vm, outline, list, slides, scroll);
    }

    /// <summary>A point in the upper half of outline row <paramref name="index"/>, i.e. the gap before it.</summary>
    private static Point Gap(Scene s, int index) =>
        s.List.ContainerFromIndex(index)!.TranslatePoint(new Point(10, 3), s.Outline)!.Value;

    private static void Drag(Scene s, RoutedEvent<DragEventArgs> routedEvent, Point at)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.Text, "x"));
        s.Outline.RaiseEvent(new DragEventArgs(routedEvent, data, s.Outline, at, KeyModifiers.None)
            { DragEffects = DragDropEffects.Copy });
        UiTestHelpers.Settle();
    }

    private static async Task Pump(int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(20);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task PumpUntil(Func<bool> condition, int timeout = 10000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeout);
        while (!condition() && DateTime.UtcNow < until)
            await Pump(50);
    }

    /// <summary>Where the gap before slides-view item <paramref name="index"/> is, from the top of the viewport.</summary>
    private static double InViewport(Scene s, int index) =>
        s.Slides.ContainerFromIndex(index)!.TranslatePoint(default, s.SlidesScroll)!.Value.Y;

    private static bool IsVisibleGap(Scene s, int index)
    {
        var y = InViewport(s, index);
        return y >= 0 && y <= s.SlidesScroll.Viewport.Height;
    }

    [TestMethod]
    public Task HeldOnAGap_ScrollsSlidesThere_WithoutMovingOutlineSelection() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var selected = s.List.SelectedIndex;
        var before = s.SlidesScroll.Offset.Y;

        Drag(s, DragDrop.DragOverEvent, Gap(s, 12));
        await Pump(200);
        Assert.AreEqual(before, s.SlidesScroll.Offset.Y, "scrolled before the dwell time");

        await PumpUntil(() => IsVisibleGap(s, 12));
        await Pump(500);

        Assert.IsTrue(IsVisibleGap(s, 12), "gap is at " + InViewport(s, 12));
        Assert.AreEqual(selected, s.List.SelectedIndex, "the outline selection moved");
        s.Window.Screenshot("outline-drag-scroll");
        s.Window.Close();
    });

    [TestMethod]
    public Task DragLeaves_NoScroll() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var before = s.SlidesScroll.Offset.Y;

        Drag(s, DragDrop.DragOverEvent, Gap(s, 12));
        Drag(s, DragDrop.DragLeaveEvent, new Point(-50, -50));
        await Pump(1600);

        Assert.AreEqual(before, s.SlidesScroll.Offset.Y);
        s.Window.Close();
    });

    [TestMethod]
    public Task LeavingOneChildForAnother_KeepsTheTimer() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var at = Gap(s, 12);
        Drag(s, DragDrop.DragOverEvent, at);

        // what Avalonia raises when the pointer crosses onto another control and then stays still
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.Text, "x"));
        foreach (var routedEvent in new[] { DragDrop.DragLeaveEvent, DragDrop.DragEnterEvent })
            s.Outline.RaiseEvent(new DragEventArgs(routedEvent, data, s.Outline, at, KeyModifiers.None));
        UiTestHelpers.Settle();

        await PumpUntil(() => IsVisibleGap(s, 12));
        Assert.IsTrue(IsVisibleGap(s, 12), "gap is at " + InViewport(s, 12));
        s.Window.Close();
    });

    [TestMethod]
    public Task ReorderingAnItem_HeldOnAGap_ScrollsSlidesThere() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var from = s.List.ContainerFromIndex(1)!.TranslatePoint(new Point(40, 10), s.Window)!.Value;
        var to = s.List.ContainerFromIndex(12)!.TranslatePoint(new Point(40, 3), s.Window)!.Value;

        s.Window.MouseMove(from);
        s.Window.MouseDown(from, MouseButton.Left);
        UiTestHelpers.Settle();
        var selected = s.List.SelectedIndex;
        s.Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        s.Window.MouseMove(to + new Point(1, 0), RawInputModifiers.LeftMouseButton);

        await PumpUntil(() => IsVisibleGap(s, 12));
        await Pump(500);

        Assert.IsTrue(IsVisibleGap(s, 12), "gap is at " + InViewport(s, 12));
        Assert.AreEqual(selected, s.List.SelectedIndex, "the outline selection moved");

        s.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        s.Window.MouseUp(to, MouseButton.Left);
        UiTestHelpers.Settle();
        s.Window.Close();
    });
}

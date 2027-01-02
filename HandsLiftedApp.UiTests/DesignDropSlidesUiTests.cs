using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Controls.Items;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;
using SkiaSharp;

namespace HandsLiftedApp.UiTests;

/// <summary>Dropping a dragged design on an item's block in the centre slides view.</summary>
[TestClass]
public class DesignDropSlidesUiTests
{
    private sealed record Setup(MainWindow Window, MainViewModel Vm, BaseSlideTheme Theme, SongItemInstance Song,
        MediaGroupItemInstance Group);

    private static CustomSlide Layout()
    {
        var layout = new CustomSlide();
        layout.SlideElements.Add(new TextElement
            { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 });
        return layout;
    }

    private static CustomSlide TextSlide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement
            { Text = text, X = 10, Y = 20, Width = 900, Height = 300, FontSize = 40 });
        return slide;
    }

    private static string TestDir()
    {
        var dir = Path.Combine(HeadlessSession.DataDir, "DesignDropSlides", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // the items, in order: a song, then a group of textSlides text slides, a blank slide and a picture
    private static Setup Open(int textSlides = 2)
    {
        DesignDropOverlay.ClearAll();
        SlideMarks.Instance.Clear();
        var window = UiTestHelpers.OpenMainWindow(1536, 912);
        var vm = (MainViewModel)window.DataContext!;

        var theme = new BaseSlideTheme { Name = "Blue", Type = SlideThemeType.General };
        theme.SetLayouts(Layout(), null, null, null, null);
        vm.Playlist.Designs.Clear();
        vm.Playlist.Designs.Add(theme);

        var dir = TestDir();
        var librarySong = new SongItem { Title = "A song" };
        librarySong.Stanzas.Add(new SongStanza(Guid.NewGuid(), "Verse 1", "Verse line"));
        librarySong.Arrangement.Add(librarySong.Stanzas[0].Id);
        Globals.Instance.SongLibraryIndex.Register(librarySong, Path.Combine(dir, "song.xml"), dir);
        var song = new SongItemInstance(vm.Playlist) { SongId = librarySong.UUID };
        vm.Playlist.Items.Add(song);

        var picture = Path.Combine(dir, "picture.png");
        using (var bitmap = new SKBitmap(64, 36))
        {
            bitmap.Erase(SKColors.SeaGreen);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(picture);
            png.SaveTo(file);
        }

        var group = new MediaGroupItemInstance(vm.Playlist) { Title = "Notices" };
        for (var i = 0; i < textSlides; i++)
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("text " + i) });
        group.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        group.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = picture });
        vm.Playlist.Items.Add(group);
        group.GenerateSlides();

        // song slides are generated after a debounce
        var clock = Stopwatch.StartNew();
        while (song.Slides.Count == 0 && clock.ElapsedMilliseconds < 10000)
        {
            UiTestHelpers.Settle();
            Thread.Sleep(20);
        }

        UiTestHelpers.Settle();
        Assert.IsTrue(song.Slides.Count > 0, "the song has no slides");
        vm.Playlist.UndoStack.Clear();
        return new Setup(window, vm, theme, song, group);
    }

    private static ItemSlidesView View(Window window, Item item) =>
        window.GetVisualDescendants().OfType<ItemSlidesView>().Single(v => ReferenceEquals(v.DataContext, item));

    private static Border Block(Window window, Item item) =>
        View(window, item).GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("item-border"));

    private static ListBoxItem Thumbnail(Window window, Item item, int index) =>
        (ListBoxItem)View(window, item).GetVisualDescendants().OfType<ListBoxWithoutKey>().Single()
            .ContainerFromIndex(index)!;

    private static Control Header(Window window, Item item) =>
        View(window, item).GetVisualDescendants().OfType<ItemIcon>().First();

    private static Grid DropContainer(Window window, Item item) =>
        View(window, item).GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "DropContainer");

    /// <summary>What a real drag is over: something inside a thumbnail.</summary>
    private static Control In(ListBoxItem thumbnail) =>
        thumbnail.GetVisualDescendants().OfType<Image>().First(i => i.IsEffectivelyVisible);

    private static DragEventArgs Drag(RoutedEvent<DragEventArgs> routedEvent, Control target, IDataTransfer data)
    {
        var args = new DragEventArgs(routedEvent, data, target, new Point(5, 5), KeyModifiers.None)
            { DragEffects = DragDropEffects.Copy };
        target.RaiseEvent(args);
        UiTestHelpers.Settle();
        return args;
    }

    private static DragEventArgs Drag(RoutedEvent<DragEventArgs> routedEvent, Control target, Setup s)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DesignDragData.Format, new DesignDragData(s.Theme.Id)));
        return Drag(routedEvent, target, data);
    }

    private static DragEventArgs Over(Control target, Setup s) => Drag(DragDrop.DragOverEvent, target, s);

    private static void Drop(Control target, Setup s) => Drag(DragDrop.DropEvent, target, s);

    private static AdornerLayer Layer(Setup s) => AdornerLayer.GetAdornerLayer(Block(s.Window, s.Group))!;

    private static Control[] Overlays(Setup s) =>
        Layer(s).Children.Where(c => c.Name == "DesignDropOverlay").ToArray();

    private static Visual?[] Adorned(Setup s) => Overlays(s).Select(AdornerLayer.GetAdornedElement).ToArray();

    private static TextElement? Body(MediaGroupItemInstance group, int index) =>
        ((MediaGroupItem.SlideItem)group.Items[index]).SlideData.SlideElements.OfType<TextElement>()
        .SingleOrDefault();

    private static void AssertRefused(Setup s, DragEventArgs args, string what)
    {
        Assert.AreEqual(DragDropEffects.None, args.DragEffects, what);
        Assert.AreEqual(0, DesignDropOverlay.Texts.Count, what);
        Assert.AreEqual(0, Layer(s).Children.Count, what);
    }

    private static void AssertTexts(params string[] texts) =>
        CollectionAssert.AreEqual(texts, DesignDropOverlay.Texts.ToArray(),
            string.Join(" | ", DesignDropOverlay.Texts));

    private static void Close(Setup s)
    {
        DesignDropOverlay.ClearAll();
        SlideMarks.Instance.Clear();
        s.Window.Close();
    }

    [TestMethod]
    public Task SongBlock_HeaderAndSlides_BothLink() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var block = Block(s.Window, s.Song);
        var was = s.Song.Design;

        var targets = new[]
        {
            Header(s.Window, s.Song), In(Thumbnail(s.Window, s.Song, 0)), DropContainer(s.Window, s.Song),
        };
        foreach (var target in targets)
        {
            var over = Over(target, s);
            Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
            AssertTexts("Link \"Blue\" to song");
            Assert.AreSame(block, Adorned(s).Single(), "the overlay is not over the block");
        }

        Assert.AreEqual(block.Bounds.Size, Overlays(s).Single().Bounds.Size);
        s.Window.Screenshot("design-drop-slides-song");

        foreach (var target in targets)
        {
            s.Vm.Playlist.UndoStack.Clear();
            Drop(target, s);
            Assert.AreEqual(s.Theme.Id, s.Song.Design);
            Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
            Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
            UiTestHelpers.Settle();
            Assert.AreEqual(was, s.Song.Design);
            Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        }

        Close(s);
    });

    [TestMethod]
    public Task GroupHeader_AppliesToAll() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var header = Header(s.Window, s.Group);

        var over = Over(header, s);

        Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
        AssertTexts("Apply \"Blue\" to 2 slides");
        Assert.AreSame(Block(s.Window, s.Group), Adorned(s).Single());
        s.Window.Screenshot("design-drop-slides-group-header");

        Drop(header, s);

        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.AreEqual(72, Body(s.Group, 0)!.FontSize);
        Assert.AreEqual(72, Body(s.Group, 1)!.FontSize);
        Assert.IsNull(Body(s.Group, 2), "the blank slide was changed");
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        Assert.AreEqual(40, Body(s.Group, 0)!.FontSize);
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        Close(s);
    });

    [TestMethod]
    public Task GroupSlide_AppliesToThatOneOnly() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var thumbnail = Thumbnail(s.Window, s.Group, 1);

        var over = Over(In(thumbnail), s);

        Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
        AssertTexts("Apply \"Blue\" to slide");
        Assert.AreSame(thumbnail, Adorned(s).Single());
        s.Window.Screenshot("design-drop-slides-thumbnail");

        Drop(In(thumbnail), s);

        Assert.AreEqual(40, Body(s.Group, 0)!.FontSize);
        Assert.AreEqual(72, Body(s.Group, 1)!.FontSize);
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        Close(s);
    });

    [TestMethod]
    public Task MarkedSlides_AllGetIt() => HeadlessSession.Run(() =>
    {
        var s = Open(textSlides: 3);
        var slides = s.Group.Slides;
        SlideMarks.Instance.Click(slides[0], s.Group, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(slides[2], s.Group, MarkModifier.Ctrl);
        UiTestHelpers.Settle();

        var over = Over(In(Thumbnail(s.Window, s.Group, 2)), s);

        Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
        AssertTexts("Apply \"Blue\" to 2 slides", "Apply \"Blue\" to 2 slides");
        CollectionAssert.AreEquivalent(
            new Visual[] { Thumbnail(s.Window, s.Group, 0), Thumbnail(s.Window, s.Group, 2) }, Adorned(s));
        s.Window.Screenshot("design-drop-slides-marked");

        // an unmarked slide is pointed at alone
        Over(In(Thumbnail(s.Window, s.Group, 1)), s);
        AssertTexts("Apply \"Blue\" to slide");

        Drop(In(Thumbnail(s.Window, s.Group, 0)), s);

        Assert.AreEqual(72, Body(s.Group, 0)!.FontSize);
        Assert.AreEqual(40, Body(s.Group, 1)!.FontSize);
        Assert.AreEqual(72, Body(s.Group, 2)!.FontSize);
        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        Close(s);
    });

    [TestMethod]
    public Task GapBetweenSlides_AndMediaSlide_AreRefused() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var container = DropContainer(s.Window, s.Group);
        var panel = Thumbnail(s.Window, s.Group, 0).GetVisualAncestors().OfType<JustifiedWrapPanel>().First();
        var refused = new (Control Target, string What)[]
        {
            (container, "slides area"),
            (panel, "gap between slides"),
            (In(Thumbnail(s.Window, s.Group, 3)), "picture"),
            (Thumbnail(s.Window, s.Group, 2), "slide without a box"),
        };

        foreach (var (target, what) in refused)
        {
            // from an accepted slide, so there is an overlay to take away
            Over(In(Thumbnail(s.Window, s.Group, 0)), s);
            Drag(DragDrop.DragLeaveEvent, In(Thumbnail(s.Window, s.Group, 0)), s);
            AssertRefused(s, Drag(DragDrop.DragEnterEvent, target, s), what + ", entering");
            AssertRefused(s, Over(target, s), what);
            Drop(target, s);
        }

        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo);
        Assert.AreEqual(4, s.Group.Items.Count);
        Close(s);
    });

    [TestMethod]
    public Task SlideBlock_ThumbnailDrop_ChangesTheBlock() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var dir = TestDir();
        var block = new SlideBlockItem { Title = "Confession" };
        block.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("line 1") });
        block.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("line 2") });
        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "c.slideblock.xml"), dir);
        var item = new SlideBlockItemInstance(s.Vm.Playlist) { SlideBlockId = block.UUID };
        s.Vm.Playlist.Items.Insert(0, item);
        UiTestHelpers.Settle();
        s.Vm.Playlist.UndoStack.Clear();

        var target = In(Thumbnail(s.Window, item, 1));
        Over(target, s);
        AssertTexts("Apply \"Blue\" to slide");
        Drop(target, s);

        double Size(int i) => ((MediaGroupItem.SlideItem)block.Items[i]).SlideData.SlideElements
            .OfType<TextElement>().Single().FontSize;

        Assert.AreEqual(40, Size(0));
        Assert.AreEqual(72, Size(1));
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        UiTestHelpers.Settle();
        Assert.AreEqual(40, Size(1));
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        Close(s);
    });

    [TestMethod]
    public Task DragLeave_RemovesOverlay() => HeadlessSession.Run(() =>
    {
        var s = Open();
        foreach (var target in new[] { Header(s.Window, s.Group), In(Thumbnail(s.Window, s.Group, 0)) })
        {
            Drag(DragDrop.DragEnterEvent, target, s);
            Assert.AreEqual(1, DesignDropOverlay.Texts.Count);

            Drag(DragDrop.DragLeaveEvent, target, s);

            Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
            Assert.AreEqual(0, Layer(s).Children.Count);
        }

        Close(s);
    });

    [TestMethod]
    public Task OtherDrags_AreAsBefore() => HeadlessSession.RunAsync(async () =>
    {
        var s = Open();
        var slideData = new DataTransfer();
        slideData.Add(DataTransferItem.Create(SlideDragDropCustomDataFormat.Format, new SlideDragDropCustomDataFormat
        {
            SourceItemUUID = s.Group.UUID,
            SourceSlideIndex = 0,
            SourceSlideIndices = new[] { 0 },
        }));

        var thumbnail = In(Thumbnail(s.Window, s.Group, 1));
        var over = Drag(DragDrop.DragOverEvent, thumbnail, slideData);
        Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
        Assert.AreEqual(1, Layer(s).Children.Count, "no insert line for a slide drag");
        Drag(DragDrop.DragLeaveEvent, thumbnail, slideData);
        Assert.AreEqual(0, Layer(s).Children.Count, "insert line left behind");

        var path = Path.Combine(TestDir(), "dropped.png");
        await File.WriteAllBytesAsync(path, new byte[] { 1 });
        var file = await s.Window.StorageProvider.TryGetFileFromPathAsync(path);
        var fileData = new DataTransfer();
        fileData.Add(DataTransferItem.CreateFile(file));
        var fileOver = Drag(DragDrop.DragOverEvent, thumbnail, fileData);
        Assert.AreEqual(DragDropEffects.Copy, fileOver.DragEffects, "a file is still accepted on the slides");

        // only a design can be dropped on the rest of the block
        var header = Header(s.Window, s.Group);
        foreach (var data in new IDataTransfer[] { slideData, fileData })
        {
            Assert.AreEqual(DragDropEffects.None, Drag(DragDrop.DragEnterEvent, header, data).DragEffects);
            Assert.AreEqual(DragDropEffects.None, Drag(DragDrop.DragOverEvent, header, data).DragEffects);
        }

        Close(s);
    });

    // a block taller than the view, scrolled so that only part of it shows
    [TestMethod]
    public Task TallBlock_OverlayStaysWithinTheSlidesView() => HeadlessSession.Run(() =>
    {
        var s = Open(textSlides: 30);
        var block = Block(s.Window, s.Group);
        var scroll = View(s.Window, s.Group).GetVisualAncestors().OfType<ScrollViewer>().First();
        scroll.Offset = new Vector(0, block.TranslatePoint(default, (Visual)scroll.Content!)!.Value.Y + 200);
        UiTestHelpers.Settle();
        Assert.IsTrue(block.TranslatePoint(default, scroll)!.Value.Y < -100,
            "did not scroll past the top");
        Assert.IsTrue(block.Bounds.Height > scroll.Bounds.Height, "the block is not tall");

        Over(Header(s.Window, s.Group), s);
        s.Window.Screenshot("design-drop-slides-tall");

        var overlay = (Panel)Overlays(s).Single();
        var tint = overlay.Children[0];
        var top = tint.TranslatePoint(default, scroll)!.Value.Y;
        var bottom = tint.TranslatePoint(new Point(0, tint.Bounds.Height), scroll)!.Value.Y;
        Assert.IsTrue(top >= -1, $"the tint starts {-top} above the slides view");
        Assert.IsTrue(bottom <= scroll.Bounds.Height + 1, $"the tint ends below the slides view at {bottom}");
        var label = overlay.GetVisualDescendants().OfType<TextBlock>().Single();
        var labelTop = label.TranslatePoint(default, scroll)!.Value.Y;
        Assert.IsTrue(labelTop > 0 && labelTop < scroll.Bounds.Height, $"the label is out of sight at {labelTop}");
        Close(s);
    });

    // the whole drag, through Avalonia's own drag and drop
    [TestMethod]
    public Task DraggingATile_ToAThumbnail_AppliesToThatSlide() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var window = s.Window;
        window.Click(window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(b => b.Name == "DesignerToggleButton"));
        var tile = window.GetVisualDescendants().OfType<DesignTile>().Single(t => t.Design == s.Theme);

        // the panel covers the group until it is scrolled up
        Thumbnail(window, s.Group, 1).BringIntoView();
        UiTestHelpers.Settle();
        var from = tile.CentreIn(window);
        var to = In(Thumbnail(window, s.Group, 1)).CentreIn(window);

        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Vector(0, -20), RawInputModifiers.LeftMouseButton);
        UiTestHelpers.Settle();
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseMove(to + new Vector(1, 0), RawInputModifiers.LeftMouseButton);
        await WaitFor(() => DesignDropOverlay.Texts.Count == 1, "no overlay over the slide");
        AssertTexts("Apply \"Blue\" to slide");
        window.Screenshot("design-drop-slides-drag");
        window.MouseUp(to, MouseButton.Left);
        await WaitFor(() => Body(s.Group, 1)!.FontSize == 72, "not applied");
        await WaitFor(() => DesignDropOverlay.Texts.Count == 0, "the overlay stayed after the drop");
        Assert.AreEqual(40, Body(s.Group, 0)!.FontSize);
        Close(s);
    });

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        UiTestHelpers.Settle();
        while (!condition())
        {
            Assert.IsTrue(clock.ElapsedMilliseconds < 10000, what);
            await Task.Delay(20);
            UiTestHelpers.Settle();
        }
    }
}

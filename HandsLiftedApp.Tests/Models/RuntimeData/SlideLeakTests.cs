using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Items;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.RuntimeData;

/// <summary>
/// Themes and the playlist outlive slides and items. Their events must not keep a discarded slide (and its
/// full-size bitmaps) in memory.
/// </summary>
[TestClass]
[DoNotParallelize] // replaces Globals.Instance.MainViewModel
public class SlideLeakTests
{
    // Objects are created in non-inlined methods so no local on the test's frame keeps them alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SongSlide(SongItemInstance parent, BaseSlideTheme theme) =>
        new(new SongSlideInstance(parent, new SongStanza(), "dropped", text: "hello") { Theme = theme });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference TitleSlide(SongItemInstance parent, BaseSlideTheme theme) =>
        new(new SongTitleSlideInstance(parent) { Theme = theme });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> SongItem(MainViewModel vm)
    {
        var item = new SongItemInstance(vm.Playlist);
        vm.Playlist.Items.Add(item);
        item.GenerateSlides();
        var refs = new List<WeakReference> { new(item) };
        refs.AddRange(item.StanzaSlides.Select(s => new WeakReference(s)));
        vm.Playlist.Items.Remove(item);
        vm.Playlist.UndoStack.Clear();
        return refs;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> ScriptureItem(MainViewModel vm)
    {
        var item = new ScriptureItemInstance(vm.Playlist);
        vm.Playlist.Items.Add(item);
        var refs = new List<WeakReference> { new(item) };
        vm.Playlist.Items.Remove(item);
        vm.Playlist.UndoStack.Clear();
        return refs;
    }

    // a removed slide block item, while the block itself stays in the library index
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> SlideBlockItem(MainViewModel vm, SlideBlockItem block)
    {
        var item = new SlideBlockItemInstance(vm.Playlist) { SlideBlockId = block.UUID };
        vm.Playlist.Items.Add(item);
        var refs = new List<WeakReference> { new(item) };
        vm.Playlist.Items.Remove(item);
        vm.Playlist.UndoStack.Clear();
        return refs;
    }

    private static async Task Collect(Func<bool> done, int attempts = 100)
    {
        // Debounced work (200 ms, 500 ms) holds its target until it has run.
        for (var i = 0; i < attempts && !done(); i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    private static Task WithViewModel(Func<MainViewModel, Task> body) => DispatcherTestThread.Run(async () =>
    {
        var previous = Globals.Instance.MainViewModel;
        var previousRenders = Globals.Instance.SlideRenderQueue.RendersSlides;
        try
        {
            var vm = new MainViewModel();
            Globals.Instance.MainViewModel = vm;
            await body(vm);
        }
        finally
        {
            Globals.Instance.MainViewModel = previous;
            Globals.Instance.SlideRenderQueue.RendersSlides = previousRenders;
        }
    });

    private static async Task AssertCollected(List<WeakReference> refs)
    {
        await Collect(() => refs.All(r => !r.IsAlive));
        var alive = refs.Where(r => r.IsAlive).Select(r => r.Target?.GetType().Name).ToList();
        Assert.AreEqual(0, alive.Count, "still in memory: " + string.Join(", ", alive));
    }

    [TestMethod]
    public Task DroppedSongSlides_AreFreed_WhileThemeAndSongItemLive() => WithViewModel(async vm =>
    {
        var theme = new BaseSlideTheme();
        var parent = new SongItemInstance(vm.Playlist);

        await AssertCollected(new() { SongSlide(parent, theme), TitleSlide(parent, theme) });

        GC.KeepAlive(theme);
        GC.KeepAlive(parent);
    });

    [TestMethod]
    public Task RemovedSongItem_IsFreed_WhilePlaylistLives() => WithViewModel(async vm =>
        await AssertCollected(SongItem(vm)));

    [TestMethod]
    public Task RemovedScriptureItem_IsFreed_WhilePlaylistLives() => WithViewModel(async vm =>
        await AssertCollected(ScriptureItem(vm)));

    [TestMethod]
    public Task RemovedSlideBlockItem_IsFreed_WhileTheBlockLives() => WithViewModel(async vm =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockLeak_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var block = new SlideBlockItem { Title = "Confession" };
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "c.slideblock.xml"), dir);

            await AssertCollected(SlideBlockItem(vm, block));

            GC.KeepAlive(block);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task LiveSongSlide_StillReRendersOnThemeEdit_AfterGarbageCollection() => WithViewModel(async vm =>
    {
        Globals.Instance.SlideRenderQueue.RendersSlides = true; // restored by WithViewModel
        var theme = new BaseSlideTheme();
        var slide = new SongSlideInstance(null, new SongStanza(), "live", text: "hello") { Theme = theme };
        var renders = 0;
        slide.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SongSlideInstance.Cached)) renders++; };

        await Collect(() => false, attempts: 3);
        theme.FontSize += 10;
        for (var i = 0; i < 100 && renders == 0; i++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.AreNotEqual(0, renders, "the theme edit no longer reaches the slide");
    });
}

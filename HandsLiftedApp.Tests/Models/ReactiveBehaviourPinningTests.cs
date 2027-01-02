using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ReactiveUI.Reactive;
using SkiaSharp;

namespace HandsLiftedApp.Tests.Models;

/// <summary>
/// Behaviour the app takes from ReactiveUI's observation engine, pinned before upgrading it. From 25.0 the
/// observation code is generated from declared types instead of inspecting objects at run time, and a path it
/// cannot follow stops updating without any exception.
/// </summary>
[TestClass]
public class ReactiveBehaviourPinningTests
{
    [TestInitialize]
    public void Setup() => Globals.Instance.AppPreferences = new AppPreferencesViewModel();

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail($"Timed out waiting for {what}");
            await Task.Delay(20);
        }
    }

    private static MediaGroupItemInstance AddGroup(PlaylistInstance p, string name, int slides)
    {
        var group = new MediaGroupItemInstance(p);
        for (var i = 0; i < slides; i++)
        {
            group.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = $"{name}{i}.png" });
        }

        group.GenerateSlides();
        p.Items.Add(group);
        return group;
    }

    [TestMethod]
    public Task LiveSlideAndSlideCount_FollowNavigationWithinAndBetweenItems() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        var first = AddGroup(p, "a", 3);
        var second = AddGroup(p, "b", 2);

        async Task Expect(MediaGroupItemInstance item, int slide, string countText)
        {
            await WaitFor(() => ReferenceEquals(p.ActiveSlide, item.Slides[slide]), $"live slide {countText}");
            await WaitFor(() => p.StageDisplaySlideCountText == countText, countText);
        }

        first.SelectedSlideIndex = 0;
        p.SelectedItemIndex = 0;
        await Expect(first, 0, "Slide 1/3");

        first.SelectedSlideIndex = 2;
        await Expect(first, 2, "Slide 3/3");

        second.SelectedSlideIndex = 1;
        p.SelectedItemIndex = 1;
        await Expect(second, 1, "Slide 2/2");

        // the observation must have moved on to the second item, and keep following it
        second.SelectedSlideIndex = 0;
        await Expect(second, 0, "Slide 1/2");

        second.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = "b2.png" });
        second.GenerateSlides();
        await WaitFor(() => p.StageDisplaySlideCountText == "Slide 1/3", "the added slide to be counted");

        p.SelectedItemIndex = 0;
        await Expect(first, 2, "Slide 3/3");
    });

    [TestMethod]
    public Task LogoBitmap_FollowsPlaylistAndAppPreference() => DispatcherTestThread.Run(async () =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"logo-{Guid.NewGuid():N}.png");
        using (var bitmap = new SKBitmap(1920, 5))
        using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
        using (var file = File.Create(path))
        {
            data.SaveTo(file);
        }

        try
        {
            var playlist = new PlaylistInstance();
            var preferences = Globals.Instance.AppPreferences;

            playlist.LogoGraphicFile = path;
            preferences.LogoGraphicFile = path;

            await WaitFor(() => playlist.LogoBitmap?.PixelSize.Height == 5, "the playlist logo");
            await WaitFor(() => preferences.LogoBitmap?.PixelSize.Height == 5, "the app logo");
        }
        finally
        {
            File.Delete(path);
        }
    });

    [TestMethod]
    public Task WhenAnyValue_DoesNotRepeatAnUnchangedReference() => DispatcherTestThread.Run(() =>
    {
        var playlist = new PlaylistInstance();
        var group = AddGroup(playlist, "a", 1);
        var emitted = new List<object>();
        using var _ = group.WhenAnyValue(x => x.Items).Subscribe(items => emitted.Add(items));

        // MediaGroupItem raises "Items" for every in-place edit; observers rely on only seeing a replacement
        group.RaisePropertyChanged(nameof(MediaGroupItem.Items));
        group.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = "a1.png" });
        Assert.AreEqual(1, emitted.Count);

        group.Items = new();
        Assert.AreEqual(2, emitted.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ThemeDerivedProperties_ArriveOnTheMainThread() => DispatcherTestThread.Run(() =>
    {
        var theme = new BaseSlideTheme();
        Dispatcher.UIThread.RunJobs();

        var raised = new List<string?>();
        var uiThread = Environment.CurrentManagedThreadId;
        var offThread = false;
        theme.PropertyChanged += (_, e) =>
        {
            raised.Add(e.PropertyName);
            offThread |= Environment.CurrentManagedThreadId != uiThread;
        };

        theme.FontSize = 100;
        theme.LineHeightEm = 2;
        theme.FontWeight = new(HandsLiftedApp.Data.Data.Models.Types.SlideFontWeight.Bold);
        Dispatcher.UIThread.RunJobs();

        Assert.AreEqual(200, theme.LineHeight);
        Assert.IsTrue(theme.CalculatedTextFontBold);
        CollectionAssert.Contains(raised, nameof(BaseSlideTheme.LineHeight));
        CollectionAssert.Contains(raised, nameof(BaseSlideTheme.CalculatedTextFontBold));
        Assert.IsFalse(offThread);
        return Task.CompletedTask;
    });
}

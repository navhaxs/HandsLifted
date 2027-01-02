using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.UiTests.Support;
using SkiaSharp;

namespace HandsLiftedApp.UiTests;

/// <summary>
/// Dropping onto the live pane switches the projector, so a drag it does not accept must be refused by every drag
/// event: a release just after the pointer reaches another control gets DragEnter and Drop, but no DragOver.
/// </summary>
[TestClass]
public class LivePaneDropUiTests
{
    private static DataTransfer SlideDrag()
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(SlideDragDropCustomDataFormat.Format, new SlideDragDropCustomDataFormat()));
        return data;
    }

    private static DataTransfer TextDrag()
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.Text, "dragged words"));
        return data;
    }

    private static DragDropEffects Drag(RoutedEvent<DragEventArgs> routedEvent, Control target, DataTransfer data,
        DragDropEffects allowed)
    {
        var args = new DragEventArgs(routedEvent, data, target, new Point(5, 5), KeyModifiers.None)
            { DragEffects = allowed };
        target.RaiseEvent(args);
        UiTestHelpers.Settle();
        return args.DragEffects;
    }

    private static void AssertRefused(DataTransfer data, DragDropEffects allowed) => HeadlessSession.Run(() =>
    {
        var window = UiTestHelpers.OpenMainWindow(1536, 912);
        var playlist = ((MainViewModel)window.DataContext!).Playlist;
        var target = Target(window);
        var state = playlist.PresentationState;
        var quickShow = new LogoSlide();
        playlist.QuickShowItem = quickShow;

        foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            Assert.AreEqual(DragDropEffects.None, Drag(routedEvent, target, data, allowed), routedEvent.Name);

        Assert.AreEqual(state, playlist.PresentationState, "the live output was switched");
        Assert.AreSame(quickShow, playlist.QuickShowItem, "the quick show slide was replaced");
        playlist.QuickShowItem = null;
        window.Close();
    }).GetAwaiter().GetResult();

    private static Grid Target(Window window) =>
        window.GetVisualDescendants().OfType<LivePane>().Single()
            .GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "DragTarget");

    [TestMethod]
    public void ASlide_IsRefused() => AssertRefused(SlideDrag(), DragDropEffects.Copy);

    [TestMethod]
    public void DataOfNoKnownKind_IsRefused() => AssertRefused(new DataTransfer(), DragDropEffects.Copy);

    // the pane only copies
    [TestMethod]
    public void ADragThatMayOnlyMove_IsRefused() => AssertRefused(TextDrag(), DragDropEffects.Move);

    // The pane has nothing to show for text: Quick Show with no slide is a black screen.
    [TestMethod]
    public void Text_IsRefused() => AssertRefused(TextDrag(), DragDropEffects.Copy);

    [TestMethod]
    public Task AFolder_LeavesTheOutputAlone() => AssertFilesLeaveOutputAlone(dir =>
        [Directory.CreateDirectory(Path.Combine(dir, "photos")).FullName]);

    // a folder whose name looks like a picture is still a folder
    [TestMethod]
    public Task AFolderNamedLikeAPicture_LeavesTheOutputAlone() => AssertFilesLeaveOutputAlone(dir =>
        [Directory.CreateDirectory(Path.Combine(dir, "album.png")).FullName]);

    [TestMethod]
    public Task ANonImageFile_LeavesTheOutputAlone() => AssertFilesLeaveOutputAlone(dir =>
        [WriteText(dir, "notes.txt")]);

    // the pane only makes image slides, so a video would be a black screen
    [TestMethod]
    public Task AVideo_LeavesTheOutputAlone() => AssertFilesLeaveOutputAlone(dir => [WriteText(dir, "clip.mp4")]);

    [TestMethod]
    public Task ADamagedPicture_LeavesTheOutputAlone() => AssertFilesLeaveOutputAlone(dir =>
        [WriteText(dir, "broken.png")]);

    [TestMethod]
    public Task APicture_IsShown() => AssertShows("picture.png", dir => [WritePng(dir, "picture.png")]);

    // not in Constants.SUPPORTED_IMAGE, but the renderer draws it
    [TestMethod]
    public Task AWebpPicture_IsShown() => AssertShows("picture.webp",
        dir => [WritePng(dir, "picture.webp", SKEncodedImageFormat.Webp)]);

    [TestMethod]
    public Task OfSeveralFiles_TheLastShowableOneIsShown() => AssertShows("second.png", dir =>
    [
        WritePng(dir, "first.png"), WritePng(dir, "second.png"), WriteText(dir, "broken.jpg"),
        WriteText(dir, "notes.txt"), Directory.CreateDirectory(Path.Combine(dir, "photos")).FullName,
    ]);

    // a browser can offer the picture's address as text beside the file
    [TestMethod]
    public Task APictureThatComesWithText_IsShown() =>
        AssertShows("picture.png", dir => [WritePng(dir, "picture.png")], withText: true);

    private static string WriteText(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, "not a picture");
        return path;
    }

    private static string WritePng(string dir, string name, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        var path = Path.Combine(dir, name);
        using var bitmap = new SKBitmap(16, 9);
        bitmap.Erase(SKColors.Red);
        using var data = bitmap.Encode(format, 90);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static async Task<DataTransfer> FileDrag(Window window, string[] paths)
    {
        var data = new DataTransfer();
        foreach (var path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await window.StorageProvider.TryGetFolderFromPathAsync(new Uri(path))
                : await window.StorageProvider.TryGetFileFromPathAsync(new Uri(path));
            data.Add(DataTransferItem.Create(DataFormat.File, item!));
        }

        return data;
    }

    private static Task AssertFilesLeaveOutputAlone(Func<string, string[]> files) => HeadlessSession.Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("livepanedrop").FullName;
        var window = UiTestHelpers.OpenMainWindow(1536, 912);
        var playlist = ((MainViewModel)window.DataContext!).Playlist;
        var target = Target(window);
        var data = await FileDrag(window, files(dir));
        var state = playlist.PresentationState;
        var quickShow = new LogoSlide();
        playlist.QuickShowItem = quickShow;

        foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            Drag(routedEvent, target, data, DragDropEffects.Copy);
        // a picture is read off the UI thread before it is shown: give a wrong switch time to happen
        for (var i = 0; i < 50; i++)
        {
            await Task.Delay(20);
            UiTestHelpers.Settle();
        }

        Assert.AreEqual(state, playlist.PresentationState, "the live output was switched");
        Assert.AreSame(quickShow, playlist.QuickShowItem, "the quick show slide was replaced");
        playlist.QuickShowItem = null;
        window.Close();
    });

    private static Task AssertShows(string expected, Func<string, string[]> files, bool withText = false) =>
        HeadlessSession.Run(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("livepanedrop").FullName;
            var window = UiTestHelpers.OpenMainWindow(1536, 912);
            var playlist = ((MainViewModel)window.DataContext!).Playlist;
            var target = Target(window);
            var state = playlist.PresentationState;
            var data = await FileDrag(window, files(dir));
            if (withText) data.Add(DataTransferItem.Create(DataFormat.Text, "https://example.test/picture.png"));

            foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
                Assert.AreEqual(DragDropEffects.Copy,
                    Drag(routedEvent, target, data, DragDropEffects.Copy | DragDropEffects.Move), routedEvent.Name);
            for (var i = 0; i < 500 && playlist.PresentationState == state; i++)
            {
                await Task.Delay(20);
                UiTestHelpers.Settle();
            }

            Assert.AreEqual(PlaylistInstance.PresentationStateEnum.QuickShow, playlist.PresentationState);
            var shown = (ImageSlideInstance)playlist.ActiveSlide;
            Assert.AreEqual(expected, Path.GetFileName(shown.SourceMediaFilePath));
            playlist.PresentationState = state;
            playlist.QuickShowItem = null;
            window.Close();
        });
}

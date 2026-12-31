using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels.Search;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Search;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class GlobalSearchUiTests
{
    private string _root = "";
    private string _songPath = "";

    // Called inside the headless session: SongItem needs ReactiveUI, which the session initialises.
    private void WriteLibraries()
    {
        _root = Path.Combine(Path.GetTempPath(), "GlobalSearchUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "songs"));
        Directory.CreateDirectory(Path.Combine(_root, "media", "May"));
        _songPath = Path.Combine(_root, "songs", "Confession Song.xml");
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(SongItem));
        using (var stream = File.Create(_songPath))
            serializer.Serialize(stream, new SongItem { Title = "Confession Song" });
        File.WriteAllBytes(Path.Combine(_root, "media", "May", "confession-bg.png"), new byte[] { 1 });
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (_root.Length == 0) return;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            Thread.Sleep(30);
        }

        return condition();
    }

    private sealed record Dialog(MainWindow Main, AddItemWindow Window)
    {
        public SearchBox Box => Window.Find<SearchBox>()!;
        public TextBox Text => Box.Find<TextBox>()!;
        public bool IsOpen => Main.OwnedWindows.Contains(Window);
        public int ItemCount => Globals.Instance.MainViewModel.Playlist.Items.Count;

        public void Press(Key key, PhysicalKey physical)
        {
            Window.KeyPress(key, RawInputModifiers.None, physical, null);
            UiTestHelpers.Settle();
        }

        /// <summary>The Add button on the row titled <paramref name="title"/>, once that row is shown.</summary>
        public Button? AddButton(string title) => Window.FindByText<TextBlock>(title)?
            .FindAncestorOfType<ListBoxItem>()?.Find<Button>();
    }

    private Dialog OpenAndType(string term)
    {
        var main = UiTestHelpers.OpenMainWindow();
        WriteLibraries();
        var songsDir = Path.Combine(_root, "songs");
        Globals.Instance.MainViewModel.LibraryViewModel.Libraries = new ObservableCollection<Library>
        {
            new SongLibrary(new LibraryConfig.LibraryDefinition
                { Label = "Songs", Directory = songsDir, Type = LibraryType.Song },
                new FileSystemSongLibrarySource(songsDir)),
            new Library(new LibraryConfig.LibraryDefinition
                { Label = "Media", Directory = Path.Combine(_root, "media") })
        };

        HandleAddItemButtonClick.ShowAddWindow(null, main);
        UiTestHelpers.Settle();
        var dialog = new Dialog(main, main.OwnedWindows.OfType<AddItemWindow>().Single());

        dialog.Text.Focus();
        dialog.Window.KeyTextInput(term);
        Assert.IsTrue(WaitFor(() => dialog.AddButton("Confession Song") != null
                                    && dialog.AddButton("confession-bg.png") != null),
            "results never appeared");
        return dialog;
    }

    [TestMethod]
    public Task TypingListsResultsFromAllLibraries() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");

        Assert.IsNotNull(dialog.Window.FindByText<TextBlock>("Media > May"));
        Assert.IsNull(dialog.Window.FindByText<TextBlock>("Libraries"), "the library tiles are still shown");
        dialog.Window.Screenshot("global-search");
        dialog.Window.Close();
    });

    [TestMethod]
    public Task AddButton_AddsItem_AndClosesDialog() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");

        dialog.Window.Click(dialog.AddButton("Confession Song")!);

        Assert.IsTrue(WaitFor(() => dialog.ItemCount == 1), "nothing was added");
        Assert.IsInstanceOfType(Globals.Instance.MainViewModel.Playlist.Items[0], typeof(SongItemInstance));
        Assert.IsFalse(dialog.IsOpen);
    });

    [TestMethod]
    public Task Escape_ClearsBox_ThenDialogStaysOpen() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");

        dialog.Press(Key.Escape, PhysicalKey.Escape);

        Assert.IsTrue(string.IsNullOrEmpty(dialog.Text.Text));
        Assert.IsTrue(dialog.IsOpen, "Escape closed the dialog");
        Assert.IsNotNull(dialog.Window.FindByText<TextBlock>("Libraries"), "the library tiles did not come back");
        dialog.Window.Close();
    });

    [TestMethod]
    public Task Enter_AfterTyping_AddsNothing_DownThenEnterAdds() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");

        dialog.Press(Key.Enter, PhysicalKey.Enter);
        Assert.AreEqual(0, dialog.ItemCount);
        Assert.IsTrue(dialog.IsOpen);

        dialog.Press(Key.Down, PhysicalKey.ArrowDown);
        dialog.Press(Key.Enter, PhysicalKey.Enter);

        Assert.IsTrue(WaitFor(() => dialog.ItemCount == 1), "Down then Enter added nothing");
        Assert.IsFalse(dialog.IsOpen);
    });

    [TestMethod]
    public Task ChoosingDeletedFile_KeepsDialogOpen() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");
        File.Delete(_songPath);

        dialog.Window.Click(dialog.AddButton("Confession Song")!);

        Assert.AreEqual(0, dialog.ItemCount);
        Assert.IsTrue(dialog.IsOpen);
        Assert.IsTrue(WaitFor(() => dialog.AddButton("Confession Song") == null), "the stale row stayed listed");
        dialog.Window.Close();
    });

    [TestMethod]
    public Task ListRefresh_WhileARowHasFocus_KeepsKeyboardWorking() => HeadlessSession.Run(() =>
    {
        var dialog = OpenAndType("confession");
        dialog.Press(Key.Down, PhysicalKey.ArrowDown);

        File.WriteAllBytes(Path.Combine(_root, "media", "May", "confession-2.png"), new byte[] { 1 });
        ((GlobalSearchViewModel)dialog.Window.Find<GlobalSearchResultsView>()!.DataContext!).Refresh();
        Assert.IsTrue(WaitFor(() => dialog.AddButton("confession-2.png") != null), "the list never refreshed");
        dialog.Press(Key.Enter, PhysicalKey.Enter);

        Assert.IsTrue(WaitFor(() => dialog.ItemCount == 1), "Enter stopped working after the refresh");
    });
}

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class UseAsTemplateUiTests
{
    // Over the main window there may be unsaved work, so the load must not count as a startup load
    // (that skips the save prompt).
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task OpeningARecent_IsAStartupLoadOnlyWithoutAMainWindow(bool overMainWindow) => HeadlessSession.Run(() =>
    {
        LoadPlaylistAction? sent = null;
        var subscription = MessageBus.Current.Listen<LoadPlaylistAction>().Subscribe(x => sent = x);
        try
        {
            var main = UiTestHelpers.OpenMainWindow();
            var viewModel = new WelcomeWindowViewModel();
            viewModel.RecentPlaylists.Add(new WelcomeWindowViewModel.RecentPlaylistEntry
                { FilePath = Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid() + ".xml"), FileName = "Gone" });
            var welcome = new WelcomeWindow { DataContext = viewModel };
            if (overMainWindow) _ = welcome.ShowDialog(main);
            else welcome.Show();
            UiTestHelpers.Settle();

            var row = welcome.GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu != null);
            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiTestHelpers.Settle();

            Assert.AreEqual(!overMainWindow, sent!.IsStartupLoad);
        }
        finally
        {
            subscription.Dispose();
        }
    });

    [TestMethod]
    public Task RecentItemContextMenu_UseAsTemplate_CreatesAndOpensTheCopy() => HeadlessSession.Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("use-as-template-").FullName;
        var source = Path.Combine(dir, "Sunday Service.xml");
        File.WriteAllText(source, "<?xml version=\"1.0\"?><Playlist><Title>Sunday Service</Title></Playlist>");

        LoadPlaylistAction? sent = null;
        var subscription = MessageBus.Current.Listen<LoadPlaylistAction>().Subscribe(x => sent = x);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var viewModel = new WelcomeWindowViewModel();
            viewModel.RecentPlaylists.Add(new WelcomeWindowViewModel.RecentPlaylistEntry
                { FilePath = source, FileName = "Sunday Service" });
            var welcome = new WelcomeWindow { DataContext = viewModel };
            welcome.Show();
            UiTestHelpers.Settle();

            var row = welcome.GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu != null);
            row.RaiseEvent(new ContextRequestedEventArgs());
            UiTestHelpers.Settle();
            Assert.IsTrue(row.Classes.Contains("menu-open"), "the row is not lit while its menu is open");
            welcome.Screenshot("use-as-template-menu-open");
            var item = row.ContextMenu!.Items.OfType<MenuItem>().First(m => (string?)m.Header == "Use as template…");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            row.ContextMenu.Close();
            UiTestHelpers.Settle();
            Assert.IsFalse(row.Classes.Contains("menu-open"), "the row stays lit after its menu closed");

            var dialog = welcome.OwnedWindows.OfType<RenameDialog>().Single();
            var nameBox = dialog.FindControl<TextBox>("NameBox")!;
            var confirm = dialog.FindControl<Button>("ConfirmButton")!;
            Assert.AreEqual("Sunday Service", nameBox.Text);

            // the prefilled name is taken: the dialog says so and stays open
            dialog.Click(confirm);
            UiTestHelpers.Settle();
            Assert.IsTrue(dialog.IsVisible);
            dialog.Screenshot("use-as-template-name-taken");

            nameBox.Text = "Easter Service";
            dialog.Click(confirm);
            UiTestHelpers.Settle();

            var created = Path.Combine(dir, "Easter Service.xml");
            Assert.IsTrue(File.Exists(created));
            Assert.AreEqual(created, sent!.FilePath);

            // cancelling at the unsaved-changes prompt must not leave the copy behind
            sent.OnCancelled!();
            Assert.IsFalse(File.Exists(created));
        }
        finally
        {
            subscription.Dispose();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}

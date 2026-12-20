using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The extracted item header block (shared by the item card and the pinned header).</summary>
[TestClass]
public class ItemHeaderViewTests
{
    [TestMethod]
    public async Task ItemHeaderView_ShowsTitleAndArrangement()
    {
        await HeadlessSession.Run(async () =>
        {
            var window = UiTestHelpers.OpenMainWindow();
            var vm = (MainViewModel)window.DataContext!;
            var data = new SongItem { Title = "Song" };
            foreach (var name in new[] { "Verse 1", "Chorus", "Verse 2" })
            {
                data.Stanzas.Add(new SongStanza(Guid.NewGuid(), name, $"{name} line"));
                data.Arrangement.Add(data.Stanzas[^1].Id);
            }

            Globals.Instance.SongLibraryIndex.Register(data, "irrelevant.xml", "irrelevant");
            var song = new SongItemInstance(vm.Playlist) { SongId = data.UUID };
            vm.Playlist.Items.Add(song);
            song.GenerateArrangementViews(); // SongId is set after construction, which built the pill list from nothing
            UiTestHelpers.Settle();
            const int expected = 3;

            var header = new ItemHeaderView { DataContext = song };
            var host = new Window { Width = 600, Height = 160, Content = header };
            host.Show();

            // pills are derived asynchronously: bounded poll, not a single Settle
            var deadline = DateTime.UtcNow.AddSeconds(3);
            int Pills() => header.GetVisualDescendants().OfType<DockPanel>().Count(d => d.Name == "PART_Container");
            while (Pills() < expected && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                await Task.Delay(20);
            }

            UiTestHelpers.Settle();
            var sac = header.Find<SongArrangementControl>();
            var tokens = sac?.FindControl<ItemsControl>("PART_ArrangementTokens");
            var dbg = $"DBG refs={song.ArrangementAsRefList?.Count} arr={song.Arrangement.Count} dc={sac?.DataContext?.GetType().Name} items={tokens?.ItemCount} size={sac?.Bounds}";
            host.Screenshot("item-header-view");

            Assert.AreEqual(expected, Pills(), "arrangement pills did not render " + dbg);
            Assert.IsNotNull(header.Find<SongArrangementControl>(), "no arrangement control in the header");
            Assert.IsNotNull(header.Find<Border>(b => b.Classes.Contains("flash-overlay")), "no flash overlay in the header");
            var titleShown = header.Find<TextBlock>(t => t.Text == "Song") != null
                             || header.Find<TextBox>(t => t.Text == "Song") != null;
            Assert.IsTrue(titleShown, "title is not shown");
            host.Close();
            window.Close();
        });
    }

    /// <summary>A C# ContextMenu subclass needs StyleKeyOverride, or it opens as an empty popup (no template).</summary>
    [TestMethod]
    public async Task ItemContextMenu_OpensWithItsEntriesRendered()
    {
        await HeadlessSession.Run(() =>
        {
            var window = UiTestHelpers.OpenMainWindow();
            var vm = (MainViewModel)window.DataContext!;
            var song = new HandsLiftedApp.Data.Models.Items.SectionHeadingItem { Title = "S" };
            var header = new ItemHeaderView { DataContext = song };
            var host = new Window { Width = 600, Height = 300, Content = header };
            host.Show();
            UiTestHelpers.Settle();

            var dock = header.GetVisualDescendants().OfType<DockPanel>().First(d => d.Name == "ItemHeader");
            var menu = dock.ContextMenu!;
            menu.Open(dock);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();

            var rendered = menu.GetVisualDescendants().OfType<MenuItem>().Where(m => m.Bounds.Height > 0).ToList();
            Assert.IsTrue(rendered.Count >= 5, $"menu opened with {rendered.Count} rendered entries (expected the 5 menu items)");
            menu.Close();
            host.Close();
            window.Close();
        });
    }
}

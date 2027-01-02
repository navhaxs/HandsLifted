using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Views.Setup;
using HandsLiftedApp.UiTests.Support;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SetupWindowScrollTests
{
    [TestMethod]
    public Task EveryTabScrollsWhenTheWindowIsSmall() => HeadlessSession.Run(() =>
    {
        var main = UiTestHelpers.OpenMainWindow();
        var window = new SetupWindow { Width = 450, Height = 110 };
        window.Show();
        UiTestHelpers.Settle();

        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            UiTestHelpers.Settle();
            var header = ((TabItem)tabs.Items[i]!).Header;

            var scroller = tabs.SelectedContent as ScrollViewer;
            Assert.IsNotNull(scroller, $"{header} tab content is not scrollable");
            Assert.IsTrue(scroller.Extent.Height > scroller.Viewport.Height, $"{header} tab has nothing to scroll");

            scroller.ScrollToEnd();
            UiTestHelpers.Settle();
            window.Screenshot($"setup-small-{header}");
            Assert.AreEqual(scroller.Extent.Height - scroller.Viewport.Height, scroller.Offset.Y, 1,
                $"{header} tab does not reach the bottom");
        }

        window.Close();
        main.Close();
    });
}

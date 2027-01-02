using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class LogoEditorViewUiTests
{
    [TestMethod]
    public Task DefaultLogoPickerCanBeScrolledToInAShortPanel() => HeadlessSession.Run(() =>
    {
        var main = UiTestHelpers.OpenMainWindow();
        var view = new LogoEditorView { DataContext = main.DataContext };
        var window = new Window { Width = 1280, Height = 150, Content = view };
        window.Show();
        UiTestHelpers.Settle();

        var picker = view.GetVisualDescendants().OfType<TextBoxFilePathPicker>().Last();
        picker.BringIntoView();
        UiTestHelpers.Settle();
        window.Screenshot("logo-editor-short-panel");

        var bottom = picker.TranslatePoint(new Point(0, picker.Bounds.Height), window)!.Value.Y;
        Assert.IsTrue(bottom <= window.ClientSize.Height + 0.5,
            $"picker bottom {bottom} is below the {window.ClientSize.Height} high window");

        window.Close();
        main.Close();
    });
}

using Avalonia.Controls;
using Avalonia.Headless;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class CustomSlideRoleUiTests
{
    [TestMethod]
    public Task RoleList_OpensDuringInlineEditing_AndPickingKeepsTheTypedText() => HeadlessSession.Run(() =>
    {
        var box = new TextElement { Text = "old", X = 100, Y = 100, Width = 800, Height = 300 };
        var slide = new CustomSlide();
        slide.SlideElements.Add(box);
        var editor = new CustomSlideEditor { DataContext = slide };
        // wide: in a narrow window the toolbar's text section wraps below its fixed height
        var window = new Window { Content = editor, Width = 1900, Height = 800 };
        window.Show();
        UiTestHelpers.Settle();

        editor.FindControl<ListBox>("ListBox")!.SelectedItem = box;
        var designer = editor.FindControl<CustomSlideDesigner>("VisualEditor")!;
        designer.BeginEdit(box, selectAll: true);
        UiTestHelpers.Settle();
        window.KeyTextInput("typed");
        UiTestHelpers.Settle();

        var toolbar = editor.FindControl<CustomSlideToolbar>("Toolbar")!;
        var button = toolbar.FindControl<Button>("RoleButton")!;
        window.Click(button);
        Assert.IsTrue(button.Flyout!.IsOpen, "the role list did not open");
        Assert.IsTrue(designer.IsEditing, "opening the role list ended inline editing");
        window.Screenshot("custom-slide-role-list");

        var body = toolbar.FindControl<StackPanel>("RoleList")!.Children.OfType<RadioButton>()
            .Single(i => (TextRole)i.Tag! == TextRole.Body);
        body.ClickInPopup();

        Assert.IsFalse(button.Flyout.IsOpen, "the list closes after a pick");
        Assert.AreEqual(TextRole.Body, box.Role);
        Assert.AreEqual("typed", box.Text);
        window.Screenshot("custom-slide-role-picked");
        window.Close();
    });
}

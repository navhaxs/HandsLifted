using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class CustomSlideWeightUiTests
{
    private static (Window Window, CustomSlideEditor Editor, CustomSlideToolbar Toolbar, TextElement Box) Open(
        SlideFontWeight weight)
    {
        var box = new TextElement
        {
            Text = "old", FontFamilyAsText = "Arial", FontWeight = weight, X = 100, Y = 100, Width = 800, Height = 300
        };
        var slide = new CustomSlide();
        slide.SlideElements.Add(box);
        var editor = new CustomSlideEditor { DataContext = slide };
        var window = new Window { Content = editor, Width = 1900, Height = 800 };
        window.Show();
        UiTestHelpers.Settle();
        editor.FindControl<ListBox>("ListBox")!.SelectedItem = box;
        UiTestHelpers.Settle();
        return (window, editor, editor.FindControl<CustomSlideToolbar>("Toolbar")!, box);
    }

    private static List<RadioButton> OpenList(Window window, CustomSlideToolbar toolbar)
    {
        var button = toolbar.FindControl<Button>("WeightButton")!;
        window.Click(button);
        Assert.IsTrue(button.Flyout!.IsOpen, "the weight list did not open");
        return toolbar.FindControl<StackPanel>("WeightList")!.Children.OfType<RadioButton>().ToList();
    }

    private static string Label(CustomSlideToolbar toolbar) => toolbar.FindControl<TextBlock>("WeightLabel")!.Text!;

    [TestMethod]
    public Task PickingAWeight_KeepsInlineEditing_StaysInStepWithBold_AndIsOneUndoStepEach() => HeadlessSession.Run(() =>
    {
        var (window, editor, toolbar, box) = Open(SlideFontWeight.Normal);
        var designer = editor.FindControl<CustomSlideDesigner>("VisualEditor")!;
        var bold = toolbar.FindControl<ToggleButton>("BoldToggle")!;
        designer.BeginEdit(box, selectAll: true);
        UiTestHelpers.Settle();
        window.KeyTextInput("typed");
        UiTestHelpers.Settle();

        var items = OpenList(window, toolbar);
        Assert.IsTrue(designer.IsEditing, "opening the list ended inline editing");
        Assert.IsTrue(items.Single(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Normal).IsChecked);
        window.Screenshot("custom-slide-weight-list");
        items.Single(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Bold).ClickInPopup();

        Assert.AreEqual(SlideFontWeight.Bold, box.FontWeight);
        Assert.IsTrue(designer.IsEditing, "picking a weight ended inline editing");
        Assert.IsFalse(toolbar.FindControl<Button>("WeightButton")!.Flyout!.IsOpen);
        Assert.IsTrue(bold.IsChecked);
        Assert.AreEqual("700", Label(toolbar));

        // a second pick straight after is a step of its own
        OpenList(window, toolbar).Single(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Black).ClickInPopup();
        Assert.AreEqual(SlideFontWeight.Black, box.FontWeight);
        Assert.IsFalse(bold.IsChecked);
        window.Screenshot("custom-slide-weight-picked");

        designer.CommitEdit();
        UiTestHelpers.Settle();
        Assert.AreEqual("typed", box.Text);

        var undo = toolbar.FindControl<Button>("UndoButton")!;
        window.Click(undo); // the typing
        window.Click(undo);
        Assert.AreEqual(SlideFontWeight.Bold, box.FontWeight);
        window.Click(undo);
        Assert.AreEqual(SlideFontWeight.Normal, box.FontWeight);
        Assert.AreEqual("400", Label(toolbar));
        Assert.IsFalse(undo.IsEnabled);
        window.Close();
    });

    [TestMethod]
    public Task AWeightTheFontLacks_IsShownAndStaysSelectable() => HeadlessSession.Run(() =>
    {
        var (window, _, toolbar, box) = Open(SlideFontWeight.Light);
        Assert.AreEqual("300", Label(toolbar));

        var items = OpenList(window, toolbar);
        var light = items.Single(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Light);
        Assert.IsTrue(light.IsChecked);
        StringAssert.Contains((string)light.Content!, "not in this font");
        Assert.IsFalse(items.Any(i => (SlideFontWeight)i.Tag! == SlideFontWeight.Thin));
        window.Screenshot("custom-slide-weight-missing");

        light.ClickInPopup();
        Assert.AreEqual(SlideFontWeight.Light, box.FontWeight);
        Assert.IsFalse(toolbar.FindControl<Button>("UndoButton")!.IsEnabled, "looking and re-picking changed something");
        window.Close();
    });
}

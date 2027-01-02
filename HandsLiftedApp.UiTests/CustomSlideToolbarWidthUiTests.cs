using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;
using MediaGroupItemEditor = HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor.MediaGroupItemEditor;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class CustomSlideToolbarWidthUiTests
{
    // everything in the text section, plus the common buttons before it
    private static readonly string[] Controls =
    {
        "UndoButton", "AddTextButton", "DeleteButton", "FontComboBox", "FontSizeBox", "WeightButton", "BoldToggle", "UnderlineToggle",
        "AlignLeftToggle", "AlignBottomToggle", "TextColourPicker", "BoxFillPicker", "RoleButton", "ShadowToggle",
        "ShadowSettingsButton", "AutofitToggle", "LineHeightBox",
    };

    private static (Window Window, CustomSlideEditor Editor, CustomSlideToolbar Toolbar, TextElement Box) Open(double width)
    {
        var box = new TextElement { Text = "old", X = 100, Y = 100, Width = 800, Height = 300 };
        var slide = new CustomSlide();
        slide.SlideElements.Add(box);
        var editor = new CustomSlideEditor { DataContext = slide };
        var window = new Window { Content = editor, Width = width, Height = 700 };
        window.Show();
        UiTestHelpers.Settle();
        editor.FindControl<ListBox>("ListBox")!.SelectedItem = box;
        UiTestHelpers.Settle();
        return (window, editor, editor.FindControl<CustomSlideToolbar>("Toolbar")!, box);
    }

    private static bool IsReachable(Window window, Control control)
    {
        // hit testing reads the last rendered frame, so render the scrolled position first
        window.CaptureRenderedFrame();
        var hit = window.InputHitTest(control.CentreIn(window)) as Visual;
        return hit != null && (ReferenceEquals(hit, control) || control.IsVisualAncestorOf(hit));
    }

    [TestMethod]
    [DataRow(700)]
    [DataRow(900)]
    [DataRow(1280)]
    [DataRow(2000)]
    public Task EveryControlCanBeBroughtIntoView_AndTheHeightStays(int width) => HeadlessSession.Run(() =>
    {
        var (window, _, toolbar, _) = Open(width);
        window.Screenshot($"custom-slide-toolbar-{width}");
        Assert.AreEqual(40, toolbar.Bounds.Height);

        foreach (var name in Controls)
        {
            var control = toolbar.FindControl<Control>(name)!;
            control.BringIntoView();
            UiTestHelpers.Settle();
            var top = control.TranslatePoint(default, toolbar)!.Value.Y;
            Assert.IsTrue(top >= 0 && top + control.Bounds.Height <= 40.5, $"{name} is clipped vertically at {width}");
            if (control.IsEffectivelyEnabled)
                Assert.IsTrue(IsReachable(window, control), $"{name} cannot be reached at {width}");
        }

        window.Close();
    });

    [TestMethod]
    public Task Narrow_ArrowsShowThereIsMore_AndScrollToTheEnds() => HeadlessSession.Run(() =>
    {
        var (window, _, toolbar, _) = Open(900);
        var left = toolbar.FindControl<RepeatButton>("ScrollLeftButton")!;
        var right = toolbar.FindControl<RepeatButton>("ScrollRightButton")!;
        var last = toolbar.FindControl<Control>("LineHeightBox")!;

        Assert.IsTrue(left.IsVisible && right.IsVisible, "no hint that there is more");
        Assert.IsFalse(left.IsEnabled);
        Assert.IsTrue(right.IsEnabled);
        Assert.IsFalse(IsReachable(window, last), "the test needs the last control to start out of view");

        for (var i = 0; i < 20 && right.IsEnabled; i++) window.Click(right);
        Assert.IsFalse(right.IsEnabled, "never reached the right end");
        Assert.IsTrue(left.IsEnabled);
        Assert.IsTrue(IsReachable(window, last), "the last control is still hidden");
        window.Screenshot("custom-slide-toolbar-900-scrolled");

        for (var i = 0; i < 20 && left.IsEnabled; i++) window.Click(left);
        Assert.IsFalse(left.IsEnabled, "never got back to the start");

        // the mouse wheel over the toolbar scrolls it too
        window.MouseWheel(toolbar.FindControl<Control>("AddTextButton")!.CentreIn(window), new Vector(0, -1));
        UiTestHelpers.Settle();
        Assert.IsTrue(left.IsEnabled, "the wheel did not scroll");
        window.Close();
    });

    // the media group editor hosts the same editor in less room: a thumbnail strip takes part of the window
    [TestMethod]
    public Task InTheSlideBlockEditor_TheToolbarScrollsToo() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "ToolbarWidthUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var slide = new CustomSlide();
            var box = new TextElement { Text = "Line", X = 100, Y = 100, Width = 800, Height = 300 };
            slide.SlideElements.Add(box);
            var block = new SlideBlockItem { Title = "Confession" };
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Confession.slideblock.xml"), dir);

            var window = SlideBlockEditorWindow.Open(block);
            window.Width = 1100;
            window.Height = 700;
            UiTestHelpers.Settle();
            MediaGroupItemEditor.SelectItemIn(window, 0);
            UiTestHelpers.Settle();
            var editor = window.GetVisualDescendants().OfType<CustomSlideEditor>().First();
            editor.FindControl<ListBox>("ListBox")!.SelectedItem = box;
            UiTestHelpers.Settle();

            var toolbar = editor.FindControl<CustomSlideToolbar>("Toolbar")!;
            window.Screenshot("custom-slide-toolbar-slide-block-editor");
            Assert.AreEqual(40, toolbar.Bounds.Height);
            Assert.IsTrue(toolbar.FindControl<RepeatButton>("ScrollRightButton")!.IsVisible);
            var last = toolbar.FindControl<Control>("LineHeightBox")!;
            last.BringIntoView();
            UiTestHelpers.Settle();
            Assert.IsTrue(IsReachable(window, last));
            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task Wide_HasNoArrows() => HeadlessSession.Run(() =>
    {
        var (window, _, toolbar, _) = Open(2000);
        Assert.IsFalse(toolbar.FindControl<RepeatButton>("ScrollLeftButton")!.IsVisible);
        Assert.IsFalse(toolbar.FindControl<RepeatButton>("ScrollRightButton")!.IsVisible);
        window.Close();
    });

    [TestMethod]
    public Task Narrow_ScrollingKeepsInlineEditing_AndFlyoutsStillOpen() => HeadlessSession.Run(() =>
    {
        var (window, editor, toolbar, box) = Open(900);
        var designer = editor.FindControl<CustomSlideDesigner>("VisualEditor")!;
        designer.BeginEdit(box, selectAll: true);
        UiTestHelpers.Settle();
        window.KeyTextInput("typed");
        UiTestHelpers.Settle();

        var right = toolbar.FindControl<RepeatButton>("ScrollRightButton")!;
        for (var i = 0; i < 20 && right.IsEnabled; i++) window.Click(right);
        Assert.IsTrue(designer.IsEditing, "scrolling ended inline editing");

        var shadow = toolbar.FindControl<Button>("ShadowSettingsButton")!;
        shadow.BringIntoView();
        UiTestHelpers.Settle();
        window.Click(shadow);
        Assert.IsTrue(shadow.Flyout!.IsOpen, "the shadow flyout did not open");
        window.Screenshot("custom-slide-toolbar-900-flyout");
        shadow.Flyout.Hide();

        // this flyout takes focus, which commits the typing (as it always has): nothing is lost
        designer.CommitEdit();
        Assert.AreEqual("typed", box.Text);
        window.Close();
    });
}

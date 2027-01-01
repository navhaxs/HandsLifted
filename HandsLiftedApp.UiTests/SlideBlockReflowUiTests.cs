using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.Reflow;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;
using MediaGroupItemEditor = HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor.MediaGroupItemEditor;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SlideBlockReflowUiTests
{
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            Thread.Sleep(50);
        }

        return condition();
    }

    private static SlideBlockItem TwoSlideBlock(string dir)
    {
        var block = new SlideBlockItem { Title = "Confession" };
        for (var i = 0; i < 2; i++)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = $"Line {i + 1}", X = 20, Y = 20, Width = 600, Height = 200 });
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        Register(block, dir);
        return block;
    }

    private static void Register(SlideBlockItem block, string dir) =>
        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Confession.slideblock.xml"), dir);

    private static void WithBlock(Action<SlideBlockEditorWindow, SlideBlockItem> body, Action<SlideBlockItem>? arrange = null,
        bool reflow = true) => InDirectory(dir =>
    {
        var block = TwoSlideBlock(dir);
        arrange?.Invoke(block);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        if (reflow) Switch(window, "ReflowMode");
        try
        {
            body(window, block);
        }
        finally
        {
            window.Close();
            UiTestHelpers.Settle();
        }
    });

    private static void InDirectory(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockReflowUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            body(dir);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    private static ReflowView Reflow(SlideBlockEditorWindow w) => w.FindControl<ReflowView>("Reflow")!;

    private static TextBox[] Boxes(SlideBlockEditorWindow w) =>
        Reflow(w).GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).ToArray();

    private static string[] BoxTexts(SlideBlockEditorWindow w) => Boxes(w).Select(b => b.Text ?? "").ToArray();

    private static Button[] RowButtons(SlideBlockEditorWindow w, string content) =>
        Reflow(w).GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && Equals(b.Content, content)).ToArray();

    private static void Switch(SlideBlockEditorWindow w, string button)
    {
        w.Click(w.FindControl<RadioButton>(button)!);
        UiTestHelpers.Settle();
    }

    private static void Type(SlideBlockEditorWindow w, TextBox box, int caret, string text)
    {
        box.Focus();
        box.CaretIndex = caret;
        w.KeyTextInput(text);
        UiTestHelpers.Settle();
    }

    private static void Focus(TextBox box, int caret)
    {
        box.Focus();
        box.CaretIndex = caret;
        UiTestHelpers.Settle();
    }

    private static void Press(SlideBlockEditorWindow w, PhysicalKey key,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, modifiers);
        UiTestHelpers.Settle();
    }

    private static void Click(SlideBlockEditorWindow w, Button button)
    {
        w.Click(button);
        UiTestHelpers.Settle();
    }

    private static Button Named(SlideBlockEditorWindow w, string name) => w.FindControl<Button>(name)!;

    private static SlideBlockEditorViewModel Vm(SlideBlockEditorWindow w) => (SlideBlockEditorViewModel)w.DataContext!;

    private static CustomSlide Slide(SlideBlockItem block, int index) =>
        ((MediaGroupItem.SlideItem)block.Items[index]).SlideData;

    private static TextElement Box(SlideBlockItem block, int index) =>
        Slide(block, index).SlideElements.OfType<TextElement>().First();

    private static string[] Texts(SlideBlockItem block) =>
        Enumerable.Range(0, block.Items.Count).Select(i => Box(block, i).Text).ToArray();

    private static void AssertTexts(SlideBlockItem block, params string[] expected) =>
        CollectionAssert.AreEqual(expected, Texts(block), string.Join(" | ", Texts(block)));

    private static void AssertFocus(SlideBlockEditorWindow w, int box, int caret)
    {
        var boxes = Boxes(w);
        Assert.IsTrue(boxes[box].IsFocused,
            $"box {box} is not focused, but {Array.FindIndex(boxes, b => b.IsFocused)}");
        Assert.AreEqual(caret, boxes[box].CaretIndex, "caret");
    }

    [TestMethod]
    public Task Reflow_ShowsOneBoxPerSlide_AndKeepsTheSlide() => HeadlessSession.Run(() => WithBlock((window, _) =>
    {
        MediaGroupItemEditor.SelectItemIn(window, 1);
        UiTestHelpers.Settle();
        var editor = window.FindControl<MediaGroupItemEditor>("Editor")!;

        Switch(window, "ReflowMode");

        CollectionAssert.AreEqual(new[] { "Line 1", "Line 2" }, BoxTexts(window));
        Assert.IsFalse(editor.IsEffectivelyVisible, "the slide editor is still shown");
        Assert.IsTrue(Boxes(window)[1].IsFocused, "the selected slide's box is not focused");
        var end = DateTime.UtcNow.AddMilliseconds(1200);
        WaitFor(() => DateTime.UtcNow >= end); // thumbnails draw after a debounce
        window.Screenshot("slide-block-reflow");

        Switch(window, "SlidesMode");

        Assert.IsTrue(editor.IsEffectivelyVisible);
        Assert.IsFalse(Reflow(window).IsEffectivelyVisible);
        Assert.AreEqual(1, editor.FindControl<ListBox>("Thumbstrip")!.SelectedIndex);
        var zoom = window.GetVisualDescendants().OfType<Avalonia.Controls.PanAndZoom.ZoomBorder>().Single();
        Assert.IsTrue(zoom.ZoomX < 1.0 && zoom.ZoomX > 0, $"the slide is not fitted: {zoom.ZoomX}");
    }, reflow: false));

    [TestMethod]
    public Task DoubleClickingAThumbnail_OpensThatSlide() => HeadlessSession.Run(() => WithBlock((window, _) =>
    {
        var thumbnail = (Control)Reflow(window).GetVisualDescendants()
            .OfType<HandsLiftedApp.Core.Render.CustomSlide.CustomSlideThumbnail>().ElementAt(1).Parent!;

        window.Click(thumbnail);
        window.Click(thumbnail);
        UiTestHelpers.Settle();

        Assert.IsTrue(window.FindControl<RadioButton>("SlidesMode")!.IsChecked);
        Assert.IsFalse(Reflow(window).IsEffectivelyVisible);
        Assert.AreEqual(1, window.FindControl<MediaGroupItemEditor>("Editor")!
            .FindControl<ListBox>("Thumbstrip")!.SelectedIndex);
    }));

    [TestMethod]
    public Task Typing_IsWrittenWhenTheBoxIsLeft() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Type(window, Boxes(window)[0], 6, "!");
        Assert.AreEqual("Line 1", Box(block, 0).Text, "written while typing");
        Assert.IsFalse(Vm(window).UndoStack.CanUndo);

        Focus(Boxes(window)[1], 0);

        Assert.AreEqual("Line 1!", Box(block, 0).Text);
        Vm(window).UndoStack.Undo();
        Assert.AreEqual("Line 1", Box(block, 0).Text);
        Assert.IsFalse(Vm(window).UndoStack.CanUndo, "one step");
    }));

    [TestMethod]
    public Task CtrlEnter_Splits_AndPutsTheCursorInTheNewBox() => HeadlessSession.Run(() =>
        WithBlock((window, block) =>
        {
            Focus(Boxes(window)[0], 4);

            Press(window, PhysicalKey.Enter, RawInputModifiers.Control);

            AssertTexts(block, "Line", "1", "Line 2");
            AssertFocus(window, 1, 0);
        }));

    // pasted text keeps its \r\n in the box, while the split counts in \n
    [TestMethod]
    public Task CtrlEnter_AfterPastedLineEndings_SplitsAtTheCursor() => HeadlessSession.Run(() =>
        WithBlock((window, block) =>
        {
            var box = Boxes(window)[0];
            box.Focus();
            box.Text = "ab\r\ncd\r\nef";
            box.CaretIndex = "ab\r\ncd".Length;
            UiTestHelpers.Settle();

            Press(window, PhysicalKey.Enter, RawInputModifiers.Control);

            AssertTexts(block, "ab\ncd", "ef", "Line 2");
            AssertFocus(window, 1, 0);
        }));

    [TestMethod]
    public Task Backspace_AtTheStart_Merges() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Focus(Boxes(window)[1], 0);

        Press(window, PhysicalKey.Backspace);

        AssertTexts(block, "Line 1\nLine 2");
        AssertFocus(window, 0, 7);
    }));

    [TestMethod]
    public Task Delete_AtTheEnd_Merges() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Focus(Boxes(window)[0], 6);

        Press(window, PhysicalKey.Delete);

        AssertTexts(block, "Line 1\nLine 2");
        AssertFocus(window, 0, 6);
    }));

    [TestMethod]
    public Task Merge_AsksWhenSomethingWouldBeLost() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        var messages = new List<string>();
        var answer = false;
        Reflow(window).ConfirmMerge = message =>
        {
            messages.Add(message);
            // the real prompt is a window of its own: the box loses the focus while it is up
            window.FindControl<TextBox>("TitleBox")!.Focus();
            return Task.FromResult(answer);
        };
        Focus(Boxes(window)[1], 0);

        Press(window, PhysicalKey.Backspace);
        AssertTexts(block, "Line 1", "Line 2");
        Assert.AreEqual(1, messages.Count);
        StringAssert.Contains(messages[0], "cross.png");
        AssertFocus(window, 1, 0); // cancelled: back where you were

        answer = true;
        Press(window, PhysicalKey.Backspace);
        AssertTexts(block, "Line 1\nLine 2");
    }, block => Slide(block, 1).SlideElements.Add(new ImageElement { FilePath = "cross.png", Width = 50, Height = 50 })));

    [TestMethod]
    public Task UpAndDown_MoveBetweenBoxes() => HeadlessSession.Run(() => WithBlock((window, _) =>
    {
        Focus(Boxes(window)[0], 2);

        Press(window, PhysicalKey.ArrowDown);
        AssertFocus(window, 1, 0);

        Press(window, PhysicalKey.ArrowUp);
        AssertFocus(window, 0, 6);
    }));

    [TestMethod]
    public Task CtrlZ_UndoesTyping_ThenTheWindowHistory() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Focus(Boxes(window)[0], 4);
        Press(window, PhysicalKey.Enter, RawInputModifiers.Control);
        AssertTexts(block, "Line", "1", "Line 2");
        Type(window, Boxes(window)[1], 0, "x");
        Assert.AreEqual("x1", Boxes(window)[1].Text);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);

        Assert.AreEqual("1", Boxes(window)[1].Text, "the box did not undo its typing");
        AssertTexts(block, "Line", "1", "Line 2");
        Focus(Boxes(window)[2], 0);
        Focus(Boxes(window)[1], 0);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        AssertTexts(block, "Line 1", "Line 2");
        CollectionAssert.AreEqual(new[] { "Line 1", "Line 2" }, BoxTexts(window));
        Assert.IsFalse(Vm(window).UndoStack.CanUndo);

        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        AssertTexts(block, "Line", "1", "Line 2");
    }));

    [TestMethod]
    public Task Undo_InReflow_FocusesTheChangedRow() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Type(window, Boxes(window)[1], 6, "!");
        Focus(Boxes(window)[0], 0);
        Assert.AreEqual("Line 2!", Box(block, 1).Text);

        Click(window, Named(window, "UndoButton"));

        Assert.IsTrue(Reflow(window).IsEffectivelyVisible, "undo left Reflow");
        Assert.AreEqual("Line 2", Boxes(window)[1].Text);
        AssertFocus(window, 1, 6); // at the end: typing carries on, Backspace does not merge upward
        Click(window, Named(window, "RedoButton"));
        AssertFocus(window, 1, 7);
    }));

    // AltGr is Ctrl+Alt, and types characters on some layouts
    [TestMethod]
    public Task CtrlAlt_IsNotAShortcut() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Type(window, Boxes(window)[0], 6, "!");
        Focus(Boxes(window)[1], 0);
        Focus(Boxes(window)[0], 4);
        const RawInputModifiers altGr = RawInputModifiers.Control | RawInputModifiers.Alt;

        Press(window, PhysicalKey.Z, altGr);
        AssertTexts(block, "Line 1!", "Line 2");

        Click(window, Named(window, "UndoButton"));
        Focus(Boxes(window)[0], 4);
        Press(window, PhysicalKey.Y, altGr);
        AssertTexts(block, "Line 1", "Line 2");

        Press(window, PhysicalKey.Enter, altGr);
        Assert.AreEqual(2, block.Items.Count, "AltGr+Enter split the slide");
    }));

    // the button takes no focus: what is typed has to be written before the step is taken
    [TestMethod]
    public Task UndoButton_WithUnwrittenTyping_UndoesThatTyping() => HeadlessSession.Run(() =>
        WithBlock((window, block) =>
        {
            Type(window, Boxes(window)[0], 6, "!");

            Click(window, Named(window, "UndoButton"));

            AssertTexts(block, "Line 1", "Line 2");
            CollectionAssert.AreEqual(new[] { "Line 1", "Line 2" }, BoxTexts(window));
            Click(window, Named(window, "RedoButton"));
            AssertTexts(block, "Line 1!", "Line 2");
        }));

    [TestMethod]
    public Task Save_WritesUnwrittenTyping() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Type(window, Boxes(window)[0], 6, "!");

        Click(window, Named(window, "SaveButton"));

        Assert.AreEqual("Line 1!", Box(block, 0).Text);
    }));

    [TestMethod]
    public Task ApplyTheme_InReflow_KeepsUnwrittenTyping() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        var layout = new CustomSlide();
        layout.SlideElements.Add(new TextElement
            { Role = TextRole.Body, X = 100, Y = 620, Width = 1720, Height = 380, FontSize = 120 });
        var theme = new BaseSlideTheme { Name = "Low", Type = SlideThemeType.General };
        theme.SetLayouts(layout, null, null, null, null);
        Type(window, Boxes(window)[0], 6, "!");

        window.ApplyTheme(theme, ThemeLayoutKind.Slide, new[] { Slide(block, 0), Slide(block, 1) });
        UiTestHelpers.Settle();

        Assert.AreEqual(620, Box(block, 0).Y);
        AssertTexts(block, "Line 1!", "Line 2");
        CollectionAssert.AreEqual(new[] { "Line 1!", "Line 2" }, BoxTexts(window));
        AssertFocus(window, 0, 7);
    }));

    [TestMethod]
    public Task HideInReflow_SkipsTheSlideInAPlaylist() => HeadlessSession.Run(() => InDirectory(dir =>
    {
        var block = TwoSlideBlock(dir);
        var playlist = new PlaylistInstance();
        var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
        playlist.Items.Add(item);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        Switch(window, "ReflowMode");

        bool[] Hidden() => item.Slides.Select(s => s.IsHidden).ToArray();

        // after a move: the flags must follow the slides, not their old positions
        Click(window, RowButtons(window, "Move down")[0]);
        Click(window, RowButtons(window, "Hide")[0]);

        Assert.IsTrue(WaitFor(() => Hidden().SequenceEqual(new[] { true, false })), "not hidden in the playlist");
        CollectionAssert.AreEqual(new[] { true, false }, new[] { Slide(block, 0).IsHidden, Slide(block, 1).IsHidden });
        Assert.AreEqual(1, RowButtons(window, "Show").Length);

        Click(window, Named(window, "UndoButton"));

        Assert.IsTrue(WaitFor(() => Hidden().SequenceEqual(new[] { false, false })), "undo did not show it again");
        Assert.AreEqual(0, RowButtons(window, "Show").Length);
        window.Close();
    }));

    [TestMethod]
    public Task RowActions_MoveDeleteAndAddBlank() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        var undo = Named(window, "UndoButton");

        Click(window, RowButtons(window, "Move down")[0]);
        AssertTexts(block, "Line 2", "Line 1");
        AssertFocus(window, 1, 0);
        Click(window, undo);
        AssertTexts(block, "Line 1", "Line 2");

        Click(window, RowButtons(window, "Move up")[0]);
        Assert.IsFalse(Vm(window).UndoStack.CanUndo, "the first row cannot move up");

        Click(window, RowButtons(window, "Delete")[0]);
        AssertTexts(block, "Line 2");
        AssertFocus(window, 0, 0);
        Click(window, undo);
        AssertTexts(block, "Line 1", "Line 2");

        Click(window, RowButtons(window, "Add below")[0]);
        AssertTexts(block, "Line 1", "", "Line 2");
        AssertFocus(window, 1, 0);
        Click(window, undo);
        AssertTexts(block, "Line 1", "Line 2");
        Assert.IsFalse(Vm(window).UndoStack.CanUndo, "each action is one step");

        // unwritten typing is a step of its own, before the action
        Type(window, Boxes(window)[0], 6, "!");
        Click(window, RowButtons(window, "Move down")[0]);
        AssertTexts(block, "Line 2", "Line 1!");
        Click(window, undo);
        AssertTexts(block, "Line 1!", "Line 2");
        Click(window, undo);
        AssertTexts(block, "Line 1", "Line 2");
    }));

    [TestMethod]
    public Task LockedRow_AddText() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Assert.AreEqual(2, Boxes(window).Length);
        Assert.IsNotNull(Reflow(window).FindByText<TextBlock>("Slide without text"));

        Click(window, RowButtons(window, "Add text").Single());

        Assert.AreEqual(3, Boxes(window).Length);
        AssertFocus(window, 2, 0);
        Assert.AreEqual(TextRole.Body, Box(block, 2).Role);
    }, block => block.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() })));

    [TestMethod]
    public Task EmptyBlock_AddSlide() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Assert.AreEqual(0, Boxes(window).Length);
        var add = Reflow(window).FindControl<Button>("AddSlideButton")!;
        Assert.IsTrue(add.IsEffectivelyVisible);

        Click(window, add);

        Assert.AreEqual(1, block.Items.Count);
        Assert.AreEqual(1, Boxes(window).Length);
        AssertFocus(window, 0, 0);
        Assert.IsFalse(add.IsEffectivelyVisible);
    }, block => block.Items.Clear()));

    [TestMethod]
    public Task Closing_WritesUnwrittenTyping() => HeadlessSession.Run(() => InDirectory(dir =>
    {
        var block = TwoSlideBlock(dir);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        Switch(window, "ReflowMode");
        Type(window, Boxes(window)[0], 6, " typed");

        window.Close();
        UiTestHelpers.Settle();

        var file = Path.Combine(dir, "Confession.slideblock.xml");
        Assert.IsTrue(WaitFor(() =>
        {
            try { return File.Exists(file) && File.ReadAllText(file).Contains("Line 1 typed"); }
            catch (IOException) { return false; } // the save is writing it
        }), "the file never got the typing");
    }));

    // TwoSlideBlock's boxes hold two lines
    private const string Overflowing = "Line 1\nLine 2\nLine 3\nLine 4\nLine 5";

    // room for the two slides' lines and the break between them, which Fit counts as a blank line
    private static void ThreeLineBoxes(SlideBlockItem block) => Box(block, 0).Height = Box(block, 1).Height = 300;

    private static Button FitButton(SlideBlockEditorWindow w) => Reflow(w).FindControl<Button>("FitButton")!;

    private static string Status(SlideBlockEditorWindow w) => Reflow(w).FindControl<TextBlock>("FitStatus")!.Text ?? "";

    private static int Flags(SlideBlockEditorWindow w) => Reflow(w).GetVisualDescendants().OfType<TextBlock>()
        .Count(t => t.IsEffectivelyVisible && t.Text == "Text doesn't fit");

    [TestMethod]
    public Task OverflowingRow_IsFlagged_AndSplitToFitClearsIt() => HeadlessSession.Run(() =>
        WithBlock((window, block) =>
        {
            Assert.AreEqual(0, Flags(window));
            Assert.AreEqual(0, RowButtons(window, "Split to fit").Length);
            var box = Boxes(window)[0];
            Type(window, box, 6, Overflowing.Substring(6));

            Assert.AreEqual(Overflowing, box.Text);
            AssertTexts(block, "Line 1", "Line 2");
            Assert.AreEqual(1, Flags(window));

            Click(window, RowButtons(window, "Split to fit").Single());

            AssertTexts(block, "Line 1\nLine 2", "Line 3\nLine 4", "Line 5", "Line 2");
            Assert.AreEqual(4, Boxes(window).Length);
            Assert.AreEqual(0, Flags(window));
            Assert.AreEqual(0, RowButtons(window, "Split to fit").Length);
            Assert.AreEqual("Changed 3 slides", Status(window));
            AssertFocus(window, 0, "Line 1\nLine 2".Length); // at the end, so that Backspace does not merge upward

            Click(window, Named(window, "UndoButton"));

            AssertTexts(block, Overflowing, "Line 2");
            Assert.AreEqual(1, Flags(window));
            var end = DateTime.UtcNow.AddMilliseconds(1200);
            WaitFor(() => DateTime.UtcNow >= end); // thumbnails draw after a debounce
            window.Screenshot("slide-block-reflow-overflow");
        }));

    [TestMethod]
    public Task Fit_ReportsWhatItDid() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Click(window, FitButton(window));

        AssertTexts(block, "Line 1\nLine 2");
        Assert.AreEqual("Changed 2 slides", Status(window));

        Click(window, FitButton(window));
        Assert.AreEqual("Everything already fits", Status(window));

        Click(window, Named(window, "UndoButton"));
        AssertTexts(block, "Line 1", "Line 2");
        Assert.AreEqual("", Status(window));

        // a fit that removes the selected slide still leaves the slide editor on a slide
        Switch(window, "SlidesMode");
        MediaGroupItemEditor.SelectItemIn(window, 1);
        UiTestHelpers.Settle();
        Switch(window, "ReflowMode");
        Click(window, FitButton(window));
        Switch(window, "SlidesMode");

        var strip = window.FindControl<MediaGroupItemEditor>("Editor")!.FindControl<ListBox>("Thumbstrip")!;
        Assert.AreEqual(1, strip.ItemCount);
        Assert.AreEqual(0, strip.SelectedIndex);
    }, ThreeLineBoxes));

    [TestMethod]
    public Task Fit_WritesUnwrittenTypingFirst() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Type(window, Boxes(window)[0], 6, "!");

        Click(window, FitButton(window));

        AssertTexts(block, "Line 1!\nLine 2");
        CollectionAssert.AreEqual(new[] { "Line 1!\nLine 2" }, BoxTexts(window));
        AssertFocus(window, 0, "Line 1!\nLine 2".Length);
        Click(window, Named(window, "UndoButton"));
        AssertTexts(block, "Line 1!", "Line 2");
    }, ThreeLineBoxes));

    [TestMethod]
    public Task Fit_SaysWhenSomethingStillDoesNotFit() => HeadlessSession.Run(() => WithBlock((window, block) =>
    {
        Click(window, FitButton(window));

        AssertTexts(block, new string('m', 30));
        Assert.AreEqual(1, Flags(window));
        Assert.AreEqual("Some text still doesn't fit", Status(window));
        Assert.IsFalse(Vm(window).UndoStack.CanUndo);

        Click(window, RowButtons(window, "Split to fit").Single());
        Assert.AreEqual("Some text still doesn't fit", Status(window));
        Assert.IsFalse(Vm(window).UndoStack.CanUndo);
    }, block =>
    {
        block.Items.RemoveAt(1);
        Box(block, 0).Text = new string('m', 30);
    }));
}

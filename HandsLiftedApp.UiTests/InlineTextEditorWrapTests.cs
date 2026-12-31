using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering.Builders;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The inline text box must not wrap a line the slide draws on one line.</summary>
[TestClass]
public class InlineTextEditorWrapTests
{
    [TestMethod]
    public Task LineThatJustFitsTheSlide_DoesNotWrapWhileTyping() => HeadlessSession.Run(() =>
    {
        // a font with ligatures: shaped with them, this line comes out wider than the slide draws it
        var el = new TextElement
        {
            Text = "office fluffy affine", FontFamilyAsText = "Segoe UI", FontWeight = SlideFontWeight.Bold,
            FontSize = 90, Width = 100, Height = 600, AutofitEnabled = true,
        };
        using (var font = CustomSlideTextLayout.CreateFont(el.ToSnapshot() with { AutofitMinRatio = 0 }))
        using (font.Typeface)
            el.Width = (int)Math.Ceiling(font.MeasureText(el.Text));

        var box = new InlineTextEditor();
        var window = new Window { Width = 1200, Height = 700, Content = new Canvas { Children = { box } } };
        window.Show();
        box.Begin(el, selectAll: false);
        UiTestHelpers.Settle();

        Assert.AreEqual(90, box.FontSize);
        Assert.AreEqual(1, box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.TextLines.Count);
        box.Cancel();
        window.Close();
    });
}

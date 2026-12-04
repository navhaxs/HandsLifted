using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using HandsLiftedApp.Controls.Converters;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Views;

/// <summary>
/// The designers bind a ColorPicker (Avalonia Color) to the model's ArgbColor through ArgbToColorConverter. Pins that the
/// binding works both ways, since a broken XAML binding produces no compiler error, only a picker that does nothing.
/// </summary>
[TestClass]
public class ArgbBindingTests
{
    [TestMethod]
    public Task ColorPicker_ShowsAndEditsThemeColour() => DispatcherTestThread.Run(() =>
    {
        var theme = new BaseSlideTheme { TextArgb = ArgbColor.Parse("#336699") };
        var picker = new ColorPicker();
        picker.Bind(ColorPicker.ColorProperty, new Binding(nameof(BaseSlideTheme.TextArgb))
        {
            Source = theme,
            Mode = BindingMode.TwoWay,
            Converter = ArgbToColorConverter.Instance,
        });

        Assert.AreEqual(Color.Parse("#336699"), picker.Color, "model -> picker");

        picker.Color = Colors.Red;
        Assert.AreEqual(ArgbColor.Parse("Red"), (ArgbColor)theme.TextColour, "picker -> model");
        Assert.AreEqual(ArgbColor.Parse("Red"), theme.TextArgb);

        theme.TextArgb = ArgbColor.Parse("#80ff00ff");
        Assert.AreEqual(Color.Parse("#80ff00ff"), picker.Color, "model change -> picker");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Brush_FollowsThemeColour() => DispatcherTestThread.Run(() =>
    {
        var theme = new BaseSlideTheme { BackgroundArgb = ArgbColor.Parse("#102030") };
        var border = new Border();
        border.Bind(Border.BackgroundProperty, new Binding(nameof(BaseSlideTheme.BackgroundArgb))
        {
            Source = theme,
            Converter = XmlColorToBrushConverter.Instance,
        });

        Assert.AreEqual(Color.Parse("#102030"), ((ISolidColorBrush)border.Background!).Color);

        theme.BackgroundArgb = ArgbColor.Parse("Red");
        Assert.AreEqual(Colors.Red, ((ISolidColorBrush)border.Background!).Color);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FontFamilyText_ConvertsToAvaloniaFontFamily() => DispatcherTestThread.Run(() =>
    {
        var theme = new BaseSlideTheme { FontFamily = "Garamond" };
        var block = new TextBlock();
        block.Bind(TextBlock.FontFamilyProperty, new Binding(nameof(BaseSlideTheme.FontFamilyAsText))
        {
            Source = theme,
            Converter = FontFamilyTextConverter.Instance,
        });

        Assert.AreEqual("Garamond", block.FontFamily.Name);

        theme.FontFamily = "Garamond, Playfair Display";
        Assert.AreEqual(FontFamily.Parse("Garamond, Playfair Display").ToString(), block.FontFamily.ToString());
        return Task.CompletedTask;
    });
}

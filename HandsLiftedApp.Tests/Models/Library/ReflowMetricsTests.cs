using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library;

[TestClass]
public class ReflowMetricsTests
{
    private static CustomSlide Layout(bool autofit)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement
        {
            Role = TextRole.Body, Width = 900, Height = 500, FontSize = 60, LineHeightEm = 1.5M,
            FontFamilyAsText = "Arial", AutofitEnabled = autofit, AutofitMinFontSizeRatio = 0.75M,
        });
        return slide;
    }

    [TestMethod]
    public Task UneditedTheme_MeasuresAsBefore() => DispatcherTestThread.Run(() =>
    {
        var metrics = ReflowMetrics.FromTheme(new BaseSlideTheme { FontSize = 100, FontFamilyAsText = "Arial" });

        Assert.AreEqual(1820, metrics.MaxWidth);
        Assert.AreEqual(920, metrics.MaxHeight);
        Assert.AreEqual(120, metrics.LineHeight, 0.001);
        Assert.AreEqual(0.5, metrics.MinScale);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task UsesTheStanzaBodyBox() => DispatcherTestThread.Run(() =>
    {
        var theme = new BaseSlideTheme { FontSize = 100, FontFamilyAsText = "Arial", StanzaLayout = Layout(autofit: true) };

        var metrics = ReflowMetrics.FromTheme(theme);

        Assert.AreEqual(900, metrics.MaxWidth);
        Assert.AreEqual(500, metrics.MaxHeight);
        Assert.AreEqual(90, metrics.LineHeight, 0.001);
        Assert.AreEqual(0.75, metrics.MinScale);
        var full = ReflowMetrics.FromTheme(new BaseSlideTheme { FontSize = 100, FontFamilyAsText = "Arial" });
        Assert.AreEqual(0.6, metrics.MeasureWidth("measure me") / full.MeasureWidth("measure me"), 0.01);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ABoxWithoutAutofit_OrNoBodyBox_FallsBackToDefault() => DispatcherTestThread.Run(() =>
    {
        Assert.AreSame(ReflowMetrics.Default,
            ReflowMetrics.FromTheme(new BaseSlideTheme { StanzaLayout = Layout(autofit: false) }));
        Assert.AreSame(ReflowMetrics.Default,
            ReflowMetrics.FromTheme(new BaseSlideTheme { StanzaLayout = new CustomSlide() }));
        return Task.CompletedTask;
    });
}

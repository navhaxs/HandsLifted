using Avalonia.Controls;
using Avalonia.Interactivity;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class ThumbnailSizeSliderUiTests
{
    private const double AvailableWidth = 1232;

    private static (ThumbnailSizeSlider Control, Slider Slider, double[] Notches, Window Window) Host(double value)
    {
        var control = new ThumbnailSizeSlider { Value = value };
        var window = new Window { Width = 300, Height = 60, Content = control };
        window.Show();
        control.AvailableWidth = AvailableWidth;
        UiTestHelpers.Settle();
        var notches = SlideGridMetrics.ColumnNotches(AvailableWidth - SlideGridMetrics.PanelInsetWidth,
            Globals.Instance.MainViewModel?.ItemWidth ?? 290);
        return (control, control.FindControl<Slider>("ThumbnailSlider")!, notches, window);
    }

    private static double ThumbPosition(Slider slider) =>
        (slider.Value - slider.Minimum) / (slider.Maximum - slider.Minimum);

    private static void Press(ThumbnailSizeSlider control, string name) =>
        control.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [TestMethod]
    public Task ColumnNotches_AreEvenlySpacedAlongTheTrack() => HeadlessSession.Run(() =>
    {
        var (control, slider, notches, window) = Host(80);

        for (var i = 0; i < notches.Length; i++)
        {
            control.Value = notches[i];
            Assert.AreEqual((double)i / (notches.Length - 1), ThumbPosition(slider), 1e-6, $"notch {i}");
        }

        window.Close();
    });

    [TestMethod]
    public Task MovingTheThumb_SetsThatNotch() => HeadlessSession.Run(() =>
    {
        var (control, slider, notches, window) = Host(80);

        slider.Value = 3;

        Assert.AreEqual(notches[3], control.Value);
        window.Close();
    });

    [TestMethod]
    public Task ResizingThePanel_LeavesTheSizeAlone() => HeadlessSession.Run(() =>
    {
        var (control, _, _, window) = Host(80);

        control.AvailableWidth = 400;
        control.AvailableWidth = 2000;

        Assert.AreEqual(80, control.Value);
        window.Close();
    });

    [TestMethod]
    public Task Buttons_StepOneColumnFromWhatIsShown() => HeadlessSession.Run(() =>
    {
        var (control, slider, notches, window) = Host(80);
        var shown = (int)slider.Value;

        Press(control, "ZoomInButton");
        Assert.AreEqual(notches[shown + 1], control.Value);
        Press(control, "ZoomOutButton");
        Assert.AreEqual(notches[shown], control.Value);

        window.Close();
    });

    [TestMethod]
    public Task WithoutAPanelWidth_TheSliderIsThePlainPercentage() => HeadlessSession.Run(() =>
    {
        var control = new ThumbnailSizeSlider { Value = 120 };
        var slider = control.FindControl<Slider>("ThumbnailSlider")!;
        Assert.AreEqual(120, slider.Value);

        slider.Value = 70;

        Assert.AreEqual(70, control.Value, 1e-9);
    });
}

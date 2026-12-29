using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.LibMpv;
using Avalonia.Media;
using HandsLiftedApp.UiTests.Support;
using LibMpv.Client;

namespace HandsLiftedApp.UiTests;

/// <summary>Real libmpv, playing a generated test pattern.</summary>
[TestClass]
public class SoftwareVideoViewTests
{
    private static MpvContext Play()
    {
        var context = new MpvContext();
        context.SetPropertyString("vo", "libmpv");
        context.SetPropertyString("force-window", "no");
        context.SetPropertyString("aid", "no");
        return context;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < 5000)
        {
            await Task.Delay(10);
            UiTestHelpers.Settle();
        }

        Assert.IsTrue(condition(), "timed out");
    }

    [TestMethod]
    public Task TwoViewsOfOneContext_ShowTheSameFrames_UntilBothLetGo() => HeadlessSession.Run(async () =>
    {
        using var context = Play();
        var first = new SoftwareVideoView { MpvContext = context };
        // Not 16:9, so the picture has to be fitted with black bars.
        var second = new SoftwareVideoView { MpvContext = context, Width = 300 };
        var window = new Window
        {
            Width = 640,
            Height = 540,
            Background = Brushes.Gray,
            Content = new StackPanel { Children = { new Border { Height = 360, Child = first }, new Border { Height = 180, Child = second } } }
        };
        window.Show();

        context.Command("loadfile", "av://lavfi:testsrc2=size=640x360:rate=30");
        await WaitUntil(() => first.GetVideoBufferBitmap() != null && second.GetVideoBufferBitmap() != null);
        UiTestHelpers.Screenshot(window, "video-two-views");

        Assert.AreSame(first.GetVideoBufferBitmap(), second.GetVideoBufferBitmap());

        first.MpvContext = null;
        Assert.IsTrue(context.IsCustomRendering(), "the second view still needs the frames");
        second.MpvContext = null;
        Assert.IsFalse(context.IsCustomRendering());
        window.Close();
    });
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HandsLiftedApp.Core.Render.CustomSlide;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The custom-slide thumbnail is drawn by the same drawer as the projector, and follows edits.</summary>
[TestClass]
public class CustomSlideThumbnailTests
{
    private static CustomSlide MakeSlide(string text = "Hello")
    {
        var slide = new CustomSlide { BackgroundArgb = ArgbColor.Parse("#ff000000") };
        slide.SlideElements.Add(new TextElement
        {
            X = 0, Y = 0, Width = 1920, Height = 1080,
            Text = text,
            FontSize = 300,
            FontWeight = SlideFontWeight.Bold,
            TextAlignment = SlideTextAlignment.Center,
            VerticalAlignment = SlideVerticalAlignment.Center,
            ForegroundArgb = ArgbColor.White,
        });
        return slide;
    }

    private static (Window Window, CustomSlideThumbnail Thumb) Host(CustomSlide slide)
    {
        var thumb = new CustomSlideThumbnail { RenderWidth = 640, DataContext = slide };
        var window = new Window { Width = 700, Height = 420, Content = thumb };
        window.Show();
        UiTestHelpers.Settle();
        return (window, thumb);
    }

    /// <summary>Pumps the dispatcher until <paramref name="condition"/> holds or a few seconds pass.</summary>
    private static async Task<bool> WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            await Task.Delay(20);
        }
        UiTestHelpers.Settle();
        return condition();
    }

    /// <summary>Columns (x) that contain at least one near-white pixel.</summary>
    private static (int Min, int Max)? WhiteSpan(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var buffer = new byte[stride * size.Height];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(buffer, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, size.Width, size.Height), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally { handle.Free(); }

        int min = int.MaxValue, max = -1;
        for (var y = 0; y < size.Height; y++)
            for (var x = 0; x < size.Width; x++)
            {
                var i = y * stride + x * 4;
                if (buffer[i] > 200 && buffer[i + 1] > 200 && buffer[i + 2] > 200)
                {
                    min = Math.Min(min, x);
                    max = Math.Max(max, x);
                }
            }

        return max < 0 ? null : (min, max);
    }

    /// <summary>
    /// The picture arrives from the render queue at some later time: the space it takes must not depend on that, or
    /// whatever sits beside a slide strip (e.g. "Insert Item") moves under the pointer.
    /// </summary>
    [TestMethod]
    public Task Thumbnail_ReservesItsSlideShape_BeforeThePictureArrives() => HeadlessSession.Run(() =>
    {
        var thumb = new CustomSlideThumbnail { Height = 48 }; // no slide: never gets a picture
        var window = new Window
        {
            Width = 700, Height = 420,
            Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { thumb } },
        };
        window.Show();
        UiTestHelpers.Settle();

        Assert.IsNull(thumb.Source);
        Assert.AreEqual(48 * 16.0 / 9, thumb.Bounds.Width, 1.0);
        window.Close();
    });

    [TestMethod]
    public async Task Thumbnail_DrawsCentredText_LikeTheProjectorDrawer()
    {
        await HeadlessSession.Run(async () =>
        {
            UiTestHelpers.OpenMainWindow().Close(); // sets Globals (render queue, preferences) the control needs
            var (window, thumb) = Host(MakeSlide());

            Assert.IsTrue(await WaitFor(() => thumb.Source is Bitmap), "thumbnail was never drawn");
            var bitmap = (Bitmap)thumb.Source!;
            Assert.AreEqual(640, bitmap.PixelSize.Width);
            Assert.AreEqual(360, bitmap.PixelSize.Height);

            // The old Avalonia-control copy ignored alignment (text hugged the left edge). Centre text spans the middle.
            var span = WhiteSpan(bitmap);
            Assert.IsNotNull(span, "no text pixels found");
            var centre = (span.Value.Min + span.Value.Max) / 2.0;
            Assert.IsTrue(Math.Abs(centre - 320) < 40, $"text is not centred: {span.Value.Min}..{span.Value.Max}");

            window.Screenshot("custom-slide-thumbnail");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Thumbnail_FollowsElementEdits()
    {
        await HeadlessSession.Run(async () =>
        {
            UiTestHelpers.OpenMainWindow().Close();
            var slide = MakeSlide("Hello");
            var (window, thumb) = Host(slide);
            Assert.IsTrue(await WaitFor(() => thumb.Source is Bitmap), "thumbnail was never drawn");
            var first = thumb.Source;

            ((TextElement)slide.SlideElements[0]).TextAlignment = SlideTextAlignment.Left;

            Assert.IsTrue(await WaitFor(() => !ReferenceEquals(thumb.Source, first) && thumb.Source is Bitmap),
                "editing an element did not redraw the thumbnail");
            var span = WhiteSpan((Bitmap)thumb.Source!);
            Assert.IsNotNull(span);
            Assert.IsTrue(span.Value.Min < 60, $"left-aligned text should start near the left edge, started at {span.Value.Min}");
            window.Close();
        });
    }
}

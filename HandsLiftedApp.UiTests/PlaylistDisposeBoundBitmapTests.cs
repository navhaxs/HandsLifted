using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.Thumbnail;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class PlaylistDisposeBoundBitmapTests
{
    // Regression (crash on the hall PC): loading a playlist disposed the outgoing slides' bitmaps while
    // Images were still bound to them, and the next layout pass threw ObjectDisposedException.
    [TestMethod]
    [DataRow(nameof(ISlideInstance.Thumbnail))]
    [DataRow(nameof(ISlideInstance.Cached))]
    public Task Layout_After_DisposeSlideRenderResources_Does_Not_Touch_A_Disposed_Bitmap(string property) =>
        HeadlessSession.Run(() =>
        {
            var slide = new FakeSlide { Cached = MakeBitmap(), Thumbnail = MakeBitmap() };
            var item = new FakeItemInstance();
            item.Slides.Add(slide);

            var image = new Image { DataContext = slide };
            image.Bind(Image.SourceProperty, new Binding(property));
            var window = new Window { Width = 200, Height = 200, Content = image };
            window.Show();
            UiTestHelpers.Settle();
            Assert.IsNotNull(image.Source, "the image should be showing the bitmap before disposal");

            PlaylistInstance.DisposeSlideRenderResources(new Item[] { item });

            image.InvalidateMeasure();
            window.UpdateLayout();

            Assert.IsNull(image.Source);
            window.Close();
        });

    private static Bitmap MakeBitmap() =>
        new WriteableBitmap(new PixelSize(4, 4), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    private sealed class FakeSlide : Slide, ISlideInstance
    {
        private Bitmap? _cached;
        private Bitmap? _thumbnail;

        public Bitmap? Cached { get => _cached; set => this.RaiseAndSetIfChanged(ref _cached, value); }
        public Bitmap? Thumbnail { get => _thumbnail; set => this.RaiseAndSetIfChanged(ref _thumbnail, value); }
        public SlideThumbnailBadge? SlideThumbnailBadge => null;
        public override string? SlideText => null;
        public override string? SlideLabel => null;
    }

    private sealed class FakeItemInstance : Item, IItemInstance
    {
        public PlaylistInstance? ParentPlaylist { get; set; }
        public int SelectedSlideIndex { get; set; }
        public Slide ActiveSlide => null!;
        public ObservableCollection<Slide> Slides { get; } = new();
    }
}

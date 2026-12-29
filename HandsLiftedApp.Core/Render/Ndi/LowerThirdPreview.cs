using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.Core.Render.Ndi;

/// <summary>A still picture of the lower third for the slide in its DataContext, drawn as the NDI output draws it.</summary>
public sealed class LowerThirdPreview : Image
{
    private Slide? _slide;
    private WriteableBitmap? _bitmap;
    private bool _attached; // draw and follow edits only while on screen

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_attached) Follow(DataContext as Slide);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Follow(DataContext as Slide);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Follow(null); // a slide outlives this control: do not let it hold on to it
    }

    private void Follow(Slide? slide)
    {
        if (_slide != null) _slide.PropertyChanged -= OnSlideEdited;
        _slide = slide;
        if (_slide != null) _slide.PropertyChanged += OnSlideEdited;
        Redraw();
    }

    private void OnSlideEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SongSlide.Text) or nameof(SongTitleSlide.Title) or nameof(SongTitleSlide.Copyright))
            Dispatcher.UIThread.Post(Redraw);
    }

    private void Redraw()
    {
        if (!_attached) return;

        _bitmap ??= new WriteableBitmap(
            new PixelSize(1920, 1080), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var buffer = _bitmap.Lock())
        {
            var info = new SKImageInfo(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, buffer.Address, buffer.RowBytes);
            var frame = new LowerThirdFrame(null, LowerThirdNdiOutput.LayoutFor(_slide), 1f, 1f, false, 0);
            LowerThirdRenderer.Draw(surface.Canvas, frame, LowerThirdNdiOutput.BackgroundPath);
            surface.Canvas.Flush();
        }

        Source = _bitmap;
        InvalidateVisual(); // the same bitmap as before does not count as a change
    }
}

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering;
using Serilog;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;
using Pure = HandsLiftedApp.Rendering.Builders.CustomSlideSpecBuilder;

namespace HandsLiftedApp.Core.Render.CustomSlide;

/// <summary>
/// Picture of a custom slide for slide lists, editors' slide strips and the stage display's next-slide view.
/// It shows the output of the one shared drawer (<c>CustomSlideDrawer</c> via <c>CustomSlideSpecBuilder</c>, the same
/// path the projector uses), so it can never look different from the live slide. DataContext is the
/// <see cref="CustomSlideModel"/>. The bitmap is drawn on the <see cref="SlideRenderQueue"/> from an immutable snapshot
/// and re-made (debounced) whenever the slide, its element list or any element changes.
/// </summary>
public class CustomSlideThumbnail : Image, IRenderable
{
    private const int DebounceMs = 150;

    /// <summary>Pixel width to draw at; 0 (default) follows <see cref="ThumbnailRenderSize.CurrentWidth"/>.</summary>
    public static readonly StyledProperty<int> RenderWidthProperty =
        AvaloniaProperty.Register<CustomSlideThumbnail, int>(nameof(RenderWidth));

    public int RenderWidth
    {
        get => GetValue(RenderWidthProperty);
        set => SetValue(RenderWidthProperty, value);
    }

    private readonly DispatcherTimer _debounce;
    private readonly HashSet<SlideElement> _watchedElements = new();
    private CustomSlideModel? _slide;
    private bool _attached;
    private int _version;

    protected override Type StyleKeyOverride => typeof(Image);

    public CustomSlideThumbnail()
    {
        Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        IsHitTestVisible = false;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DebounceMs) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            StartRender();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Watch(DataContext as CustomSlideModel);
        StartRender();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        _debounce.Stop();
        _version++; // a render still in flight must not touch the control
        Watch(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (!_attached) return;
        Watch(DataContext as CustomSlideModel);
        StartRender();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RenderWidthProperty && _attached)
            RequestRender();
    }

    // ---- layout ----------------------------------------------------------------------------------------------------

    /// <summary>The shape of a slide: what the space is reserved for until the picture arrives.</summary>
    private static readonly Size SlideShape = new(1920, 1080);

    // The picture is drawn later, off the UI thread. Without this the control has no size until then, and whatever
    // sits beside it (the "Insert Item" button after a slide strip) jumps away from under the pointer.
    protected override Size MeasureOverride(Size availableSize) =>
        Source != null ? base.MeasureOverride(availableSize) : PlaceholderSize(availableSize);

    protected override Size ArrangeOverride(Size finalSize) =>
        Source != null ? base.ArrangeOverride(finalSize) : PlaceholderSize(finalSize);

    private Size PlaceholderSize(Size available) =>
        double.IsInfinity(available.Width) && double.IsInfinity(available.Height)
            ? default
            : Stretch.CalculateSize(available, SlideShape, StretchDirection);

    // Called by the render queue (a pool thread) when the thumbnail size bucket changed: hop to the UI thread, where
    // the slide can be read, and draw again at the new width.
    void IRenderable.Render() => Dispatcher.UIThread.Post(() =>
    {
        if (_attached) StartRender();
    }, DispatcherPriority.Background);

    // ---- change tracking -------------------------------------------------------------------------------------------

    private void Watch(CustomSlideModel? slide)
    {
        if (ReferenceEquals(slide, _slide)) return;

        if (_slide != null)
        {
            _slide.PropertyChanged -= OnSlideChanged;
            _slide.SlideElements.CollectionChanged -= OnElementsChanged;
            UnwatchElements();
        }

        _slide = slide;

        if (_slide != null)
        {
            _slide.PropertyChanged += OnSlideChanged;
            _slide.SlideElements.CollectionChanged += OnElementsChanged;
            WatchElements();
        }
    }

    private void WatchElements()
    {
        if (_slide == null) return;
        foreach (var element in _slide.SlideElements)
            if (_watchedElements.Add(element))
                element.PropertyChanged += OnElementChanged;
    }

    private void UnwatchElements()
    {
        foreach (var element in _watchedElements)
            element.PropertyChanged -= OnElementChanged;
        _watchedElements.Clear();
    }

    private void OnSlideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomSlideModel.SlideElements) && _slide != null)
        {
            // the whole collection was replaced: follow the new one
            UnwatchElements();
            _slide.SlideElements.CollectionChanged -= OnElementsChanged;
            _slide.SlideElements.CollectionChanged += OnElementsChanged;
            WatchElements();
        }

        RequestRender();
    }

    private void OnElementsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UnwatchElements();
        WatchElements();
        RequestRender();
    }

    private void OnElementChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Calculated* are derived views that follow a real property change, which already asked for a render.
        if (e.PropertyName?.StartsWith("Calculated", StringComparison.Ordinal) == true) return;
        RequestRender();
    }

    // ---- rendering -------------------------------------------------------------------------------------------------

    private void RequestRender()
    {
        if (!_attached) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private void StartRender()
    {
        _debounce.Stop();
        var slide = _slide;
        if (slide == null)
        {
            ReplaceSource(null);
            return;
        }

        // Snapshot on the UI thread (the model is live and mutable); everything after that works on the copy.
        var snapshot = slide.ToSnapshot();
        var width = RenderWidth > 0 ? RenderWidth : ThumbnailRenderSize.CurrentWidth;
        var version = ++_version;
        if (RenderWidth <= 0) ThumbnailRenderSize.Track(this);

        _ = Globals.Instance.SlideRenderQueue.EnqueueAsync(() =>
        {
            Bitmap? bitmap = null;
            try
            {
                var spec = Pure.Build(snapshot);
                if (spec != null)
                {
                    try { bitmap = BitmapUtils.RenderThumbnail(spec, width); }
                    finally { (spec.Background as SkiaBitmapBackground)?.Bitmap.Dispose(); }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[CustomSlideThumbnail] Failed to render thumbnail");
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (version != _version || !_attached)
                {
                    bitmap?.Dispose(); // superseded, or the control is gone
                    return;
                }

                ReplaceSource(bitmap);
            }, DispatcherPriority.Background);
        });
    }

    private void ReplaceSource(Bitmap? bitmap)
    {
        var old = Source as Bitmap;
        Source = bitmap;
        old?.Dispose();
    }
}

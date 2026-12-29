using System.Globalization;
using Avalonia.Data;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AvaloniaNDI;
using LibMpv.Client;
using Serilog;

namespace Avalonia.Controls.LibMpv;

/// <summary>
/// Shows the video of an <see cref="LibMpv.Client.MpvContext"/>. mpv renders on the thread of the context's
/// <see cref="MpvFrameSource"/>; this only copies the latest finished frame onto the screen.
/// </summary>
public class SoftwareVideoView : Control, IGetVideoBufferBitmap
{
    // One bitmap per source, however many views show it, so each frame is copied once. UI thread only.
    private sealed class SharedFrame
    {
        public WriteableBitmap? Bitmap;
        public long Version;
        public int Views;
    }

    private static readonly Dictionary<MpvFrameSource, SharedFrame> SharedFrames = new();

    // Captured on the UI thread: frames are announced on the render thread.
    private readonly Dispatcher _dispatcher = Dispatcher.UIThread;

    private MpvContext? _mpvContext;
    private MpvFrameSource? _source;
    private WriteableBitmap? _currentBitmap;
    private int _redrawPending;

    public static readonly DirectProperty<SoftwareVideoView, MpvContext?> MpvContextProperty =
        AvaloniaProperty.RegisterDirect<SoftwareVideoView, MpvContext?>(
            nameof(MpvContext),
            o => o.MpvContext,
            (o, v) => o.MpvContext = v,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowFpsProperty =
        AvaloniaProperty.Register<SoftwareVideoView, bool>(nameof(ShowFps));

    public bool ShowFps
    {
        get => GetValue(ShowFpsProperty);
        set => SetValue(ShowFpsProperty, value);
    }

    public MpvContext? MpvContext
    {
        get => _mpvContext;
        set
        {
            if (ReferenceEquals(value, _mpvContext)) return;

            Disconnect();
            _mpvContext = value;

            if (_mpvContext != null)
            {
                _source = MpvFrameSource.Acquire(_mpvContext);
                if (!SharedFrames.TryGetValue(_source, out var shared))
                    SharedFrames[_source] = shared = new SharedFrame();
                shared.Views++;
                _source.FrameReady += OnFrameReady;
                Log.Information("SoftwareVideoView connected to an MPV context ({Views} views)", shared.Views);
            }

            InvalidateVisual();
        }
    }

    private void Disconnect()
    {
        _currentBitmap = null;
        if (_source == null) return;

        _source.FrameReady -= OnFrameReady;
        if (SharedFrames.TryGetValue(_source, out var shared) && --shared.Views == 0)
        {
            shared.Bitmap?.Dispose();
            SharedFrames.Remove(_source);
        }

        // Stops rendering (and so playback) once nothing else holds the source.
        _source.Release();
        _source = null;
    }

    public override void Render(DrawingContext context)
    {
        if (VisualRoot == null || _source == null || !IsVisible) return;
        if (Bounds.Width < 1 || Bounds.Height < 1) return;
        if (!SharedFrames.TryGetValue(_source, out var shared)) return;

        var version = _source.Version;
        if (version != shared.Version)
        {
            shared.Bitmap ??= new WriteableBitmap(
                new PixelSize(_source.Width, _source.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using var locked = shared.Bitmap.Lock();
            if (_source.CopyLatest(locked.Address, locked.RowBytes))
                shared.Version = version;
        }

        _currentBitmap = shared.Version > 0 ? shared.Bitmap : null;

        if (_currentBitmap != null)
        {
            // The frame is 16:9 whatever shape the view is: black bars rather than a stretched picture.
            var frame = new Size(_currentBitmap.PixelSize.Width, _currentBitmap.PixelSize.Height);
            var whole = new Rect(Bounds.Size);
            var fitted = whole.CenterRect(new Rect(frame * Math.Min(whole.Width / frame.Width, whole.Height / frame.Height)));
            // Only when the shapes really differ, not for a rounding sliver.
            if (whole.Width - fitted.Width > 1 || whole.Height - fitted.Height > 1)
                context.FillRectangle(Brushes.Black, whole);
            else
                fitted = whole;
            context.DrawImage(_currentBitmap, new Rect(frame), fitted);
        }

        if (ShowFps)
        {
            DrawFps(context);
        }
    }

    // On the render thread. One redraw in the queue at a time, however far behind the UI thread is.
    private void OnFrameReady()
    {
        if (Interlocked.Exchange(ref _redrawPending, 1) == 1) return;
        _dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref _redrawPending, 0);
            InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromLogicalTree(e);
        if (_mpvContext != null)
        {
            Log.Information("Unregistered SoftwareVideoView from MPV context");
            MpvContext = null;
        }
    }

    private DateTime _lastFpsUpdate = DateTime.Now;
    private int _frameCount = 0;
    private double _currentFps = 0;

    private void DrawFps(DrawingContext context)
    {
        _frameCount++;
        var now = DateTime.Now;
        var elapsed = (now - _lastFpsUpdate).TotalSeconds;

        // Update FPS calculation every second
        if (elapsed >= 1.0)
        {
            _currentFps = _frameCount / elapsed;
            _frameCount = 0;
            _lastFpsUpdate = now;
        }

        // Create the FPS text
        var text = new FormattedText(
            $"FPS: {_currentFps:F1}",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            14,
            Brushes.LightGreen);

        // Draw semi-transparent background
        var padding = 4;
        var background = new Rect(
            0,
            0,
            text.Width + (padding * 2),
            text.Height + (padding * 2));

        context.FillRectangle(
            new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)),
            background);

        // Draw text
        context.DrawText(
            text,
            new Point(padding, padding));
    }

    public WriteableBitmap? GetVideoBufferBitmap()
    {
        return _currentBitmap;
    }
}
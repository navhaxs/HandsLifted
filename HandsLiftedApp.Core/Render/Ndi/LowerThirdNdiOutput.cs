using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using AvaloniaNDI;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using Serilog;
using SkiaSharp;

namespace HandsLiftedApp.Core.Render.Ndi;

/// <summary>
/// The lyrics (lower third) NDI output. The UI thread says which slide is live; a thread of its own draws the frames
/// and sends them, so neither drawing nor the fade ever waits on the UI thread.
/// </summary>
public sealed class LowerThirdNdiOutput : IDisposable
{
    /// <summary>The strip behind the text.</summary>
    public const string BackgroundPath = "avares://HandsLiftedApp.Core/Assets/DefaultTheme/default-bg.png";

    private const int Width = 1920;
    private const int Height = 1080;

    // An unchanging picture is repeated this often, for receivers that joined or dropped a frame.
    private static readonly TimeSpan StaticInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan IdlePoll = TimeSpan.FromMilliseconds(100);

    private readonly INdiFrameSink _sink;
    private readonly LowerThirdTransition _transition = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AutoResetEvent _changed = new(false);
    private readonly Thread _thread;
    private volatile bool _stopping;

    private Slide? _slide;
    private bool _disposed;

    public LowerThirdNdiOutput(INdiFrameSink sink)
    {
        _sink = sink;
        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "LowerThirdNdi" };
        _thread.Start();
    }

    /// <summary>Fades to the lower third of <paramref name="slide"/>; only song slides have one.</summary>
    public void Show(Slide? slide, TimeSpan fade)
    {
        if (_disposed || ReferenceEquals(slide, _slide))
            return;

        if (_slide != null) _slide.PropertyChanged -= OnSlideEdited;
        _slide = slide;
        if (_slide != null) _slide.PropertyChanged += OnSlideEdited;

        _transition.Show(LayoutFor(slide), fade, _clock.Elapsed);
        _changed.Set();
    }

    private void OnSlideEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SongSlide.Text) or nameof(SongTitleSlide.Title)
            or nameof(SongTitleSlide.Copyright)))
            return;

        _transition.Replace(LayoutFor(_slide));
        _changed.Set();
    }

    internal static LowerThirdLayout? LayoutFor(Slide? slide) => slide switch
    {
        SongSlide song => LowerThirdLayout.Create(new LowerThirdLyrics(song.Text)),
        SongTitleSlide title => LowerThirdLayout.Create(new LowerThirdSongTitle(title.Title, title.Copyright)),
        _ => null
    };

    private void RenderLoop()
    {
        var pixels = Marshal.AllocHGlobal(Width * Height * 4);
        var colorType = OperatingSystem.IsMacOS() ? SKColorType.Rgba8888 : SKColorType.Bgra8888;
        LowerThirdFrame? sent = null; // null: the next frame goes out whatever it holds
        var sentAt = TimeSpan.Zero;

        try
        {
            while (!_stopping)
            {
                try
                {
                    if (!_sink.HasReceivers)
                    {
                        sent = null;
                        _changed.WaitOne(IdlePoll);
                        continue;
                    }

                    var frame = _transition.Sample(_clock.Elapsed);
                    var sinceSent = _clock.Elapsed - sentAt;
                    // "Was animating" sends the finished frame once after a fade.
                    if (sent is { IsAnimating: false } last && !frame.IsAnimating && last.Version == frame.Version &&
                        sinceSent < StaticInterval)
                    {
                        var wait = StaticInterval - sinceSent;
                        _changed.WaitOne(wait < IdlePoll ? wait : IdlePoll);
                        continue;
                    }

                    LowerThirdRenderer.RenderStraightAlpha(frame, pixels, Width, Height, colorType, BackgroundPath);
                    _sink.SendVideo(pixels, Width, Height, Width * 4);
                    sent = frame;
                    sentAt = _clock.Elapsed;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "[NDI] Lower third frame failed");
                    _changed.WaitOne(TimeSpan.FromSeconds(5));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(pixels);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_slide != null) _slide.PropertyChanged -= OnSlideEdited;
        _slide = null;

        _stopping = true;
        _changed.Set();
        if (!_thread.Join(TimeSpan.FromSeconds(2)))
            Log.Warning("[NDI] Lower third thread did not exit within 2 s");
        _sink.Dispose();
    }
}

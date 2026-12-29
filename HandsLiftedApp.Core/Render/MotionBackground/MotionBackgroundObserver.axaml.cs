using System;
using Avalonia.Controls;
using HandsLiftedApp.Core.Services;

namespace HandsLiftedApp.Core.Render.MotionBackground;

/// <summary>
/// Shows the motion background: whichever context <see cref="MotionBackgroundService"/> says is playing, faded to
/// the opacity it asks for. The live preview, projector and stage display each have one.
/// </summary>
public partial class MotionBackgroundObserver : UserControl, IDisposable
{
    private IDisposable? _contextSubscription;
    private IDisposable? _opacitySubscription;

    public MotionBackgroundObserver()
    {
        InitializeComponent();

        // Both are published on the UI thread and must be applied at once: the context is disposed straight after
        // null is published.
        _contextSubscription = MotionBackgroundService.ActiveContext
            .Subscribe(context => VideoView.MpvContext = context);
        _opacitySubscription = MotionBackgroundService.VideoOpacity
            .Subscribe(opacity => Opacity = opacity);
    }

    public void Dispose()
    {
        _contextSubscription?.Dispose();
        _contextSubscription = null;
        _opacitySubscription?.Dispose();
        _opacitySubscription = null;
        VideoView.MpvContext = null;
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Dispose();
    }
}

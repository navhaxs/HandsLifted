using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using HandsLiftedApp.Core.Services;

namespace HandsLiftedApp.Core.Render.VideoLayer
{
    /// <summary>
    /// Shows the video slide layer: whatever <see cref="VideoLayerService"/> says, at the opacity it asks for. It
    /// keeps showing a video slide while that fades out after navigating away. Several exist (main window, projector,
    /// stage display); the main NDI output follows the same service.
    /// </summary>
    public partial class VideoLayerRenderer : UserControl
    {
        private IDisposable? _slideSubscription;
        private IDisposable? _opacitySubscription;

        public VideoLayerRenderer()
        {
            InitializeComponent();

            Opacity = 0;
            // The duration is set per fade; the easing is the one VideoLayerService samples by the clock for NDI.
            _transition = new DoubleTransition
            {
                Property = OpacityProperty,
                Duration = TimeSpan.Zero,
                Easing = new CubicEaseInOut()
            };
            Transitions = new Transitions { _transition };
        }

        private readonly DoubleTransition _transition;

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _slideSubscription?.Dispose();
            _opacitySubscription?.Dispose();

            // Both are published on the UI thread and applied at once.
            _slideSubscription = VideoLayerService.Slide.Subscribe(slide => DataContext = slide);
            _opacitySubscription = VideoLayerService.Opacity.Subscribe(fade =>
            {
                _transition.Duration = fade.Duration;
                Opacity = fade.Opacity;
            });
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _slideSubscription?.Dispose();
            _slideSubscription = null;
            _opacitySubscription?.Dispose();
            _opacitySubscription = null;
            DataContext = null;
        }
    }
}

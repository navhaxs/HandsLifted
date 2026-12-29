using Avalonia;
using Avalonia.Controls;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Views;

namespace HandsLiftedApp.Core.Render
{
    /// <summary>
    /// A view of the video context, nothing more. Playback (loadfile, stop) is driven by <c>VideoSlidePlayer</c> from
    /// the active slide; views come and go with windows and must not touch it.
    /// </summary>
    public partial class MpvVideoSlideRenderer : UserControl
    {
        public MpvVideoSlideRenderer()
        {
            InitializeComponent();

            this.AttachedToVisualTree += VideoSlideRenderer_AttachedToVisualTree;
            this.DetachedFromVisualTree += MpvVideoSlideRenderer_DetachedFromVisualTree;
        }

        private void MpvVideoSlideRenderer_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            VideoView.MpvContext = null;
        }

        private void VideoSlideRenderer_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (this.DataContext is VideoSlideInstance)
                VideoView.MpvContext = Globals.Instance.MpvContextInstance;
        }
    }
}

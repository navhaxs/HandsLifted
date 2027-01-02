using System;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using ReactiveUI.Reactive;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Views.StageDisplayLayout
{
    public partial class DefaultLayout : UserControl
    {
        private IDisposable? _slideSubscription;
        private MainViewModel? _vm;
        private int _transitionGeneration;

        public DefaultLayout()
        {
            InitializeComponent();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            Resubscribe();
        }

        protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Resubscribe();
        }

        private void Resubscribe()
        {
            _slideSubscription?.Dispose();

            if (DataContext is not MainViewModel vm) return;
            _vm = vm;

            // Path through vm.Playlist: see LivePane (a replaced PlaylistInstance must re-bind).
            _slideSubscription = vm
                .WhenAnyValue(v => v.Playlist.ActiveSlide, v => v.Playlist.LogoGraphicFile, (slide, _) => slide)
                .Subscribe(OnActiveSlideChanged);
        }

        protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _slideSubscription?.Dispose();
        }

        private async void OnActiveSlideChanged(Slide? slide)
        {
            int myGeneration = Interlocked.Increment(ref _transitionGeneration);

            // Cached and bounded: never a File.Exists/decode on the UI thread, never a wait on a stalled share.
            var logoPath = await SlideSpecResolver.ResolveLogoForSlideAsync(slide, _vm?.Playlist);
            if (myGeneration != _transitionGeneration) return;

            SlideRenderSpec? spec = SlideSpecResolver.Resolve(slide, logoPath);

            // Pre-warm the shared bitmap cache ourselves — see ProjectorWindow.OnActiveSlideChanged
            // for why relying solely on LivePane's preload to win the race isn't safe.
            if (spec?.Background is ImageBackground)
                await Task.Run(() => SlideRenderer.Preload(spec));
            if (myGeneration != _transitionGeneration) return;

            await Task.Yield();
            if (myGeneration != _transitionGeneration) return;

            if (MotionBackgroundService.IsCurrentlyTransitioning)
            {
                StageSlideCanvas.Transition(null, MotionBackgroundService.CrossFadeOutDuration);

                await MotionBackgroundService.IsTransitioning
                    .Where(v => !v)
                    .FirstAsync()
                    .Timeout(TimeSpan.FromSeconds(10))
                    .Catch(Observable.Return(false));
                if (myGeneration != _transitionGeneration) return;

                StageSlideCanvas.Transition(spec, MotionBackgroundService.CrossFadeInDuration);
            }
            else
            {
                StageSlideCanvas.Transition(spec, TimeSpan.FromMilliseconds(_vm?.Playlist.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120));
            }
        }

    }
}

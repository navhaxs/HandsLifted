using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.VideoLayer;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Slides;
using ReactiveUI.Reactive;
using Serilog;
using SkiaSharp;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Views
{
    public partial class LivePane : UserControl
    {
        private IDisposable? _slideSubscription;
        private IDisposable? _navActionSubscription;
        private readonly VideoSlidePlayer _videoPlayer = new();
        private MainViewModel? _vm;
        private int _transitionGeneration;
        private int _dropGeneration;
        private CancellationTokenSource? _prevFlashCts;
        private CancellationTokenSource? _nextFlashCts;
        private static readonly TimeSpan NavFlashDuration = TimeSpan.FromMilliseconds(200);

        public LivePane()
        {
            InitializeComponent();

            // The video layer fades as long as the slides do: the user's fade duration (per item or playlist-wide).
            _videoPlayer.FadeDuration = () => TimeSpan.FromMilliseconds(
                _vm?.Playlist?.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120);

            _navActionSubscription = MessageBus.Current.Listen<ActionMessage>()
                .Subscribe(OnNavActionMessage);

            SetupDnd(
                "Files",
                async d =>
                {
                    if (Assembly.GetEntryAssembly()?.GetModules().FirstOrDefault()?.FullyQualifiedName is { } name &&
                        TopLevel.GetTopLevel(this) is { } topLevel &&
                        await topLevel.StorageProvider.TryGetFileFromPathAsync(name) is { } storageFile)
                    {
                        d.Add(DataTransferItem.Create(DataFormat.File, storageFile));
                    }
                },
                DragDropEffects.Copy);
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            _slideSubscription?.Dispose();

            if (DataContext is not MainViewModel vm) return;
            _vm = vm;

            // Path through vm.Playlist (not vm.Playlist.WhenAnyValue): "New playlist" replaces the
            // PlaylistInstance, and a subscription on the old instance would go permanently stale.
            _slideSubscription = vm
                .WhenAnyValue(v => v.Playlist.ActiveSlide, v => v.Playlist.LogoGraphicFile, (slide, _) => slide)
                .Subscribe(OnActiveSlideChanged);
        }

        protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _slideSubscription?.Dispose();
            _videoPlayer.Dispose();
            _navActionSubscription?.Dispose();
            _prevFlashCts?.Cancel();
            _nextFlashCts?.Cancel();
        }

        private void OnNavActionMessage(ActionMessage message)
        {
            switch (message.Action)
            {
                case ActionMessage.NavigateSlideAction.NextSlide:
                    Dispatcher.UIThread.Post(() => FlashNavButton(NextSlideButton, ref _nextFlashCts));
                    break;
                case ActionMessage.NavigateSlideAction.PreviousSlide:
                    Dispatcher.UIThread.Post(() => FlashNavButton(PrevSlideButton, ref _prevFlashCts));
                    break;
            }
        }

        private void FlashNavButton(Button button, ref CancellationTokenSource? cts)
        {
            cts?.Cancel();
            var localCts = new CancellationTokenSource();
            cts = localCts;

            button.Classes.Add("nav-flash");

            Task.Delay(NavFlashDuration, localCts.Token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                Dispatcher.UIThread.Post(() => button.Classes.Remove("nav-flash"));
            }, TaskScheduler.Default);
        }

        private async void OnActiveSlideChanged(Slide? slide)
        {
            // Before any await. The only driver of video playback: the other windows just show frames.
            _videoPlayer.Show(slide);

            // Generation token: if another slide change fires while we are preloading,
            // our token will be stale and we must not call Transition() — doing so would
            // override the newer slide with an out-of-order result.
            int myGeneration = System.Threading.Interlocked.Increment(ref _transitionGeneration);

            // Cached and bounded: never a File.Exists/decode on the UI thread, never a wait on a stalled share.
            var logoPath = await SlideSpecResolver.ResolveLogoForSlideAsync(slide, _vm?.Playlist);
            if (myGeneration != _transitionGeneration) return;
            Log.Verbose("[LivePane] OnActiveSlideChanged: {SlideType}, ImagePath={Path}, LogoPath={Logo}",
                slide?.GetType().Name ?? "null",
                (slide as ImageSlideInstance)?.SourceMediaFilePath ?? "-",
                logoPath ?? "-");

            SlideRenderSpec? spec = SlideSpecResolver.Resolve(slide, logoPath);

            // Pre-warm bitmap cache on a background thread so the render thread never
            // has to decode a large image during the first transition frame.
            if (spec?.Background is ImageBackground)
                await Task.Run(() => SlideRenderer.Preload(spec));

            // Bail out if a newer slide change arrived while we were preloading.
            if (myGeneration != _transitionGeneration) return;

            // Yield so that ActiveItem bindings (MotionBackgroundLayer) have a chance to
            // fire and arm the cross-fade gate before we check it.
            await Task.Yield();
            if (myGeneration != _transitionGeneration) return;

            if (MotionBackgroundService.IsCurrentlyTransitioning)
            {
                // Phase 1: fade out old text in sync with the outgoing video.
                LivePreviewCanvas.Transition(null, MotionBackgroundService.CrossFadeOutDuration);

                // Wait until the new video begins its fade-in.
                await MotionBackgroundService.IsTransitioning
                    .Where(v => !v)
                    .FirstAsync()
                    .Timeout(TimeSpan.FromSeconds(10))
                    .Catch(Observable.Return(false));
                if (myGeneration != _transitionGeneration) return;

                // Phase 2: fade in new text in sync with the incoming video.
                LivePreviewCanvas.Transition(spec, MotionBackgroundService.CrossFadeInDuration);
            }
            else
            {
                // No video cross-fade — use the user's slide transition duration.
                LivePreviewCanvas.Transition(spec, TimeSpan.FromMilliseconds(_vm?.Playlist.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120));
            }
        }

        private void SetupDnd(string suffix, Func<DataTransfer, Task> factory, DragDropEffects effects)
        {
            // The one rule for what the pane takes. Each drag event must apply it: Avalonia raises DragEnter, not
            // DragOver, as the pointer reaches another control, so a release there goes straight to Drop.
            static DragDropEffects AcceptedEffects(DragEventArgs e)
            {
                // picture files only, and never a design: that goes onto items, not to the live output
                if (e.DataTransfer.Contains(DesignDragData.Format) || PictureFiles(e.DataTransfer).Length == 0)
                    return DragDropEffects.None;

                return e.Source is Control c && c.Name == "MoveTarget"
                    ? e.DragEffects & DragDropEffects.Move
                    : e.DragEffects & DragDropEffects.Copy;
            }

            void DragEnterOrOver(object? sender, DragEventArgs e) => e.DragEffects = AcceptedEffects(e);

            async void Drop(object? sender, DragEventArgs e)
            {
                e.DragEffects = AcceptedEffects(e);
                // refused: the live output stays as it is
                if (e.DragEffects == DragDropEffects.None) return;

                // the data is only good until this handler first awaits
                await ShowDroppedPicture(PictureFiles(e.DataTransfer));
            }

            AddHandler(DragDrop.DropEvent, Drop);
            AddHandler(DragDrop.DragOverEvent, DragEnterOrOver);
            AddHandler(DragDrop.DragEnterEvent, DragEnterOrOver);
        }

        // SUPPORTED_IMAGE, plus the other formats the renderer draws
        private static readonly string[] DroppablePictures =
            Constants.SUPPORTED_IMAGE.Concat(new[] { "gif", "webp" }).ToArray();

        /// <summary>Paths of the dragged files that are pictures by name. Folders are never included.</summary>
        private static string[] PictureFiles(IDataTransfer data) =>
            (data.TryGetFiles() ?? Array.Empty<IStorageItem>())
            .OfType<IStorageFile>()
            .Select(file => file.TryGetLocalPath())
            .OfType<string>()
            .Where(path => DroppablePictures.Contains(
                Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase))
            .ToArray();

        private static bool CanBeDrawn(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var bitmap = SKBitmap.Decode(stream);
                return bitmap != null;
            }
            catch (Exception e)
            {
                Log.Warning(e, "[LivePane] Could not read dropped picture: {Path}", path);
                return false;
            }
        }

        /// <summary>
        /// Quick Shows the last of <paramref name="paths"/> that can be drawn; with none, the output is left alone.
        /// </summary>
        private async Task ShowDroppedPicture(string[] paths)
        {
            var playlist = Globals.Instance.MainViewModel.Playlist;
            var liveBefore = playlist.ActiveSlide;
            var myDrop = ++_dropGeneration;

            // a name says nothing about the contents, and the file may be on a slow share
            var path = await Task.Run(() => paths.LastOrDefault(CanBeDrawn));

            // a later drop, or anything else that changed the output meanwhile, wins
            if (path == null || myDrop != _dropGeneration
                             || !ReferenceEquals(playlist, Globals.Instance.MainViewModel.Playlist)
                             || !ReferenceEquals(liveBefore, playlist.ActiveSlide))
                return;

            var quickSlide = new ImageSlideInstance(path);
            quickSlide.OnPreloadSlide();
            // TODO this doesnt let the slides XFADE between consecutive QuickShowItems. implement a slot A and slot B mechanism
            playlist.QuickShowItem = quickSlide;
            playlist.PresentationState = PlaylistInstance.PresentationStateEnum.QuickShow;
            _dropState.Text = Path.GetFileName(path);
        }
    }
}
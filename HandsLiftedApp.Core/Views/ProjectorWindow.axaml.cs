using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HandsLiftedApp.Common;
using HandsLiftedApp.Core.Controller;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Utils.MacOS;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Extensions;
using ReactiveUI;
using Serilog;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Views
{
    public partial class ProjectorWindow : Window, INotifyPropertyChanged
    {
        public ProjectorWindow()
        {
            InitializeComponent();

            if (Design.IsDesignMode)
                return;

            Globals.Instance.WhenAnyValue(g => g.ShowOutputWindowsInTaskbar)
                .Subscribe(show => this.ShowInTaskbar = show);

            // Main NDI output (motion background + slide canvas + video layer):
            // high-res when a motion background is playing, a slide transition is active, or a video
            // slide is live (otherwise the 500 ms static throttle limits video to ~2 fps).
            NdiMainContainer.IsContentHighResCheckFunc = _ =>
                MotionBackgroundService.CurrentContext != null
                || MainSlideCanvas.IsTransitioning
                || _vm?.Playlist?.ActiveSlide is VideoSlideInstance;

            // Lyrics NDI output (AltSlideRenderer only): high-res during slide transitions and for a short
            // settle window after every slide change. The lyrics content swaps the moment ActiveSlide
            // changes (before the canvas transition starts, and the container's Child never changes so it
            // has no change detection of its own), so without the window the new lower third is only
            // sampled by the 2 fps static throttle and half-laid-out frames can get sent.
            NdiLyricsContainer.IsContentHighResCheckFunc = _ =>
                MainSlideCanvas.IsTransitioning || DateTime.UtcNow < _lyricsHighResUntil;

            // Fades of the whole lower third (to/from "no lyrics") are applied to the NDI frame's alpha
            // channel, not by changing a visual's opacity (see AltSlideRenderer.OutputAlpha).
            LyricsRenderer.OutputAlphaChanged += a => NdiLyricsContainer.AlphaMultiplier = a;

            // Same fade length as the main slides (the playlist's per-item transition setting).
            LyricsRenderer.FadeDurationProvider = () =>
                TimeSpan.FromMilliseconds(_vm?.Playlist?.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120);

            Log.Information("Created ProjectorWindow");

            if (OperatingSystem.IsWindows())
            {
                WindowUtils.RegisterWindowWatcher(this);
            }

            this.WhenAnyValue(value => value.IsVisible).Subscribe(isVisible =>
            {
                Log.Information("ProjectorWindow IsVisible {State}", isVisible);

                // TODO macOS: keep awake
                if (OperatingSystem.IsWindows() && !Debugger.IsAttached)
                {
                    Caffeine.KeepAwake(isVisible);
                }
            });

            MessageBus.Current.Listen<OutputDisplayConfigurationChangeMessage>()
                .Subscribe(async msg =>
                {
                    if (IsVisible && msg.ChangedDisplay == OutputDisplayConfigurationChangeMessage.Display.Projector)
                    {
                        Dispatcher.UIThread.InvokeAsync(() =>
                            WindowUtils.ShowAndRestoreWindowBounds(this,
                                Globals.Instance.AppPreferences.OutputDisplayBounds));
                    }
                });

            RegisterControlsOverlayTimer();
           
            this.PositionChanged += (s, e) =>
            {
                BoundPosition = e.Point;
                if (aTimer != null && ControlsOverlay.IsVisible)
                {
                    aTimer.Stop();
                    aTimer.Start();
                }
            };
        }

        private IDisposable? _slideSubscription;
        private MainViewModel? _vm;
        private int _transitionGeneration;

        // Lyrics NDI output stays at full frame rate until this instant (see IsContentHighResCheckFunc).
        private DateTime _lyricsHighResUntil = DateTime.MinValue;
        private static readonly TimeSpan LyricsHighResSettle = TimeSpan.FromMilliseconds(600);

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            _slideSubscription?.Dispose();

            if (DataContext is not MainViewModel vm) return;
            _vm = vm;

            // Path through vm.Playlist: see LivePane (a replaced PlaylistInstance must re-bind).
            _slideSubscription = vm
                .WhenAnyValue(v => v.Playlist.ActiveSlide, v => v.Playlist.LogoGraphicFile, (slide, _) => slide)
                .Subscribe(OnActiveSlideChanged);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _slideSubscription?.Dispose();
        }

        private async void OnActiveSlideChanged(Slide? slide)
        {
            int myGeneration = System.Threading.Interlocked.Increment(ref _transitionGeneration);
            _lyricsHighResUntil = DateTime.UtcNow + LyricsHighResSettle;

            // Cached and bounded: never a File.Exists/decode on the UI thread, never a wait on a stalled share.
            var logoPath = await SlideSpecResolver.ResolveLogoForSlideAsync(slide, _vm?.Playlist);
            if (myGeneration != _transitionGeneration) return;
            Log.Verbose("[ProjectorWindow] OnActiveSlideChanged: {SlideType}, ImagePath={Path}, LogoPath={Logo}",
                slide?.GetType().Name ?? "null",
                (slide as ImageSlideInstance)?.SourceMediaFilePath ?? "-",
                logoPath ?? "-");

            SlideRenderSpec? spec = SlideSpecResolver.Resolve(slide, logoPath);

            // Pre-warm the shared bitmap cache ourselves rather than relying on LivePane's own
            // preload to win the race — LivePane.OnActiveSlideChanged fires from the same
            // ActiveSlide change but this window's Transition() was not gated on it finishing,
            // so on a cold cache miss this window could still hit SlideRenderer.Draw's synchronous
            // decode on the render thread. LoadCachedBitmap is lock-protected and dedupes a
            // simultaneous decode of the same path, so calling Preload from both windows is safe.
            if (spec?.Background is ImageBackground)
                await Task.Run(() => SlideRenderer.Preload(spec));
            if (myGeneration != _transitionGeneration) return;

            // Yield so that ActiveItem bindings (MotionBackgroundLayer) have a chance to
            // fire and arm the cross-fade gate before we check it.
            await Task.Yield();
            if (myGeneration != _transitionGeneration) return;

            // Skip animation when the projector window is hidden — avoids starting a
            // DispatcherTimer that fires InvalidateVisual() on an invisible window.
            if (!IsVisible)
            {
                MainSlideCanvas.Spec = spec;
                return;
            }

            if (MotionBackgroundService.IsCurrentlyTransitioning)
            {
                // Phase 1: fade out old text in sync with the outgoing video.
                MainSlideCanvas.Transition(null, MotionBackgroundService.CrossFadeOutDuration);

                // Wait until the new video begins its fade-in.
                await MotionBackgroundService.IsTransitioning
                    .Where(v => !v)
                    .FirstAsync()
                    .Timeout(TimeSpan.FromSeconds(10))
                    .Catch(Observable.Return(false));
                if (myGeneration != _transitionGeneration) return;

                // Phase 2: fade in new text in sync with the incoming video.
                MainSlideCanvas.Transition(spec, MotionBackgroundService.CrossFadeInDuration);
            }
            else
            {
                // No video cross-fade — use the user's slide transition duration.
                MainSlideCanvas.Transition(spec, TimeSpan.FromMilliseconds(_vm?.Playlist.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120));
            }
        }

        private bool _isFullScreen = false;
        public bool IsFullScreen
        {
            get => _isFullScreen;
            set => SetProperty(ref _isFullScreen, value);
        }
        
        private PixelPoint _boundPosition;

        public PixelPoint BoundPosition
        {
            get => _boundPosition;
            set => SetProperty(ref _boundPosition, value);
        }

        private System.Timers.Timer? aTimer;
        public void RegisterControlsOverlayTimer()
        {
            ControlsOverlay.IsVisible = false;

            aTimer = new System.Timers.Timer();
            aTimer.Elapsed += ((sender, args) =>
            {
                aTimer.Stop();
                Dispatcher.UIThread.InvokeAsync(() => ControlsOverlay.IsVisible = false);
            });
            aTimer.Interval = 5000; // ~ 5 seconds
            aTimer.AutoReset = false; // one-shot; restarted on each pointer move

            this.PointerMoved += (sender, args) =>
            {
                ControlsOverlay.IsVisible = true;
                aTimer.Stop();
                aTimer.Start();
            };
        }
        
        Rect? previousBounds = null;
        PixelPoint? previousPosition = null;

        public void onToggleFullscreen()
        {
            bool isRequestingFullscreen = !IsFullScreen;
            
            SetTopmost(isRequestingFullscreen);

            if (OperatingSystem.IsMacOS())
            {
                this.WindowDecorations = isRequestingFullscreen ? WindowDecorations.None : WindowDecorations.Full;
            }
            
            if (isRequestingFullscreen)
            {
                var screen = Screens.ScreenFromPoint(Position) ?? Screens.ScreenFromWindow(this);

                if (screen == null)
                {
                    Log.Error("Unable to find screen for projector window");
                    return;
                }

                this.previousBounds = this.Bounds;
                this.previousPosition = this.Position;
                
                this.Height = screen.Bounds.Height;
                this.Width = screen.Bounds.Width;
                
                this.Position = screen.Bounds.Position;
            }
            
            if (OperatingSystem.IsWindows())
            {
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    this.WindowState = isRequestingFullscreen ? WindowState.FullScreen : WindowState.Normal;
                    

                    if (!isRequestingFullscreen && previousBounds != null)
                    {
                        // Dispatcher.UIThread.InvokeAsync(() =>
                        // {
                        //     Thread.Sleep(1_000);

                            this.Height = previousBounds.Value.Height;
                            this.Width = previousBounds.Value.Width;
                        // });
                    }
                });
            }
            
            if (OperatingSystem.IsMacOS() && !isRequestingFullscreen)
            {
                this.Position = (PixelPoint)previousPosition;

                this.Height = previousBounds.Value.Height;
                this.Width = previousBounds.Value.Width;
            }
            
            IsFullScreen = isRequestingFullscreen;
        }

        private void ProjectorWindow_DoubleTapped(object? sender, TappedEventArgs e)
        {
            if (ControlExtension.FindAncestor<Button>((Control)e.Source) != null)
                return;

            onToggleFullscreen();
        }

        private void ProjectorWindow_KeyDown(object? sender, KeyEventArgs e)
        {
            // var window = TopLevel.GetTopLevel(this);
            //
            // // if (!window.IsFocused)
            // // {
            // //     return;
            // // }
            //
            // // TODO: if a textbox, datepicker etc is selected - then skip this func.
            // var focusManager = TopLevel.GetTopLevel(this).FocusManager;
            // var focusedElement = focusManager.GetFocusedElement();
            //
            // if (focusedElement is TextBox || focusedElement is DatePicker)
            //     return;

            KeyboardSlideNavigation.OnKeyDown(e);
        }

        private void Window_OnClosing(object? sender, WindowClosingEventArgs e)
        {
            // During app shutdown, allow the close so the visual tree is properly
            // detached — this lets NDISendContainer.DetachedFromVisualTree fire
            // Dispose(), which calls send_destroy() and terminates NDI native threads.
            // Suppressing close during shutdown leaves native threads running and hangs the process.
            if (Globals.Instance.IsShuttingDown)
                return;

            this.IsVisible = false;
            e.Cancel = true;
        }

        private void ToggleFullscreen_OnClick(object? sender, RoutedEventArgs e)
        {
            onToggleFullscreen();
        }

        private void ToggleTopmost_OnClick(object? sender, RoutedEventArgs e)
        {
            SetTopmost(!this.Topmost);
        }

        private void SetTopmost(bool requestTopmost)
        {
            // do not set Topmost flag on macOS - check if this breaks on Windows OS
            // Topmost = requestTopmost;
            
            if (OperatingSystem.IsMacOS())
            {
                if (requestTopmost)
                {
                    MacWindowLevel.RaiseAboveDock(this);
                }
                else
                {
                    MacWindowLevel.RestoreToNormal(this);
                }
            }
        }

        private void Close_OnClick(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void PreviousButton_OnClick(object? sender, RoutedEventArgs e)
        {
            MessageBus.Current.SendMessage(new ActionMessage()
                { Action = ActionMessage.NavigateSlideAction.PreviousSlide });
        }

        private void NextButton_OnClick(object? sender, RoutedEventArgs e)
        {
            MessageBus.Current.SendMessage(new ActionMessage()
                { Action = ActionMessage.NavigateSlideAction.NextSlide });
        }

        private void FullscreenToggleButton_OnClick(object? sender, RoutedEventArgs e)
        {
            onToggleFullscreen();
        }

        #region INotifyPropertyChanged

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        #endregion

        #region "disable topmost when contextmenu is open, because macOS fullscreen hack will otherwise hide it"
        private void ContextMenu_OnOpening(object? sender, CancelEventArgs e)
        {
            SetTopmost(false);
        }

        private void ContextMenu_OnClosing(object? sender, CancelEventArgs e)
        {
            SetTopmost(IsFullScreen);
        }
        #endregion
    }
}
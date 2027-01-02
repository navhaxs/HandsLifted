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
using AvaloniaNDI;
using HandsLiftedApp.Core.Render.Ndi;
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
using ReactiveUI.Reactive;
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

            // Both NDI outputs draw and send on threads of their own, so they carry on while this window is hidden.
            // OnActiveSlideChanged tells them what is live.
            var mainSender = new NdiSender();
            _mainOutput = new MainNdiOutput(mainSender, () => MotionBackgroundService.VideoOpacityNow,
                () => VideoLayerService.OpacityNow);
            // The video slide layer, which outlasts the active slide while it fades out. Like the motion
            // background: no ObserveOn, the output must let go of a context before the player stops it.
            _videoLayerSubscription = VideoLayerService.Slide.Subscribe(SetNdiVideo);
            Globals.Instance.WhenAnyValue(g => g.AppPreferences.NdiMainOutputName)
                .Subscribe(name => mainSender.Name = name);
            // No ObserveOn: the output must let go of a context before MotionBackgroundPlayer disposes it.
            _motionSubscription = MotionBackgroundService.ActiveContext.Subscribe(context =>
                _mainOutput.SetMotion(context == null ? null : MpvVideoFrames.Acquire(context)));

            var lyricsSender = new NdiSender();
            _lyricsOutput = new LowerThirdNdiOutput(lyricsSender);
            Globals.Instance.WhenAnyValue(g => g.AppPreferences.NdiLyricsOutputName)
                .Subscribe(name => lyricsSender.Name = name);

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
        private LowerThirdNdiOutput? _lyricsOutput;
        private MainNdiOutput? _mainOutput;
        private IDisposable? _motionSubscription;
        private IDisposable? _videoLayerSubscription;
        private Slide? _ndiSlide;

        /// <summary>Stops the outputs that run on their own threads. For app exit: closing the window only hides it.</summary>
        public void DisposeNdiOutputs()
        {
            _motionSubscription?.Dispose();
            _videoLayerSubscription?.Dispose();
            _ndiVideoGate?.Dispose();
            _ndiVideoGate = null;
            _mainOutput?.Dispose();
            _lyricsOutput?.Dispose();
        }

        // Before any await, and only when the slide changes: the main output shows only frames newer than this call, so
        // that the previous video's last picture never appears on the new slide.
        private void SetNdiVideo(Slide? slide)
        {
            if (ReferenceEquals(slide, _ndiSlide)) return;
            _ndiSlide = slide;

            _ndiVideoGate?.Dispose();
            _ndiVideoGate = null;

            var context = Globals.Instance.MpvContextInstance;
            var frames = slide is VideoSlideInstance && context != null ? MpvVideoFrames.Acquire(context) : null;
            if (_mainOutput == null)
            {
                frames?.Dispose();
                return;
            }

            // Black until the new file really plays: the context still delivers the previous video's frames until then.
            _mainOutput.SetVideoAwaitingStart(frames);
            if (frames != null && slide is VideoSlideInstance video)
            {
                var output = _mainOutput;
                _ndiVideoGate = new VideoStartGate(video, context!, () => output.VideoStarted(frames));
            }
        }

        private VideoStartGate? _ndiVideoGate;

        // The window's canvas only animates while it can be seen; the NDI output always does.
        private void ShowSlide(SlideRenderSpec? spec, TimeSpan fade)
        {
            _mainOutput?.Show(spec, fade);

            if (IsVisible)
                MainSlideCanvas.Transition(spec, fade);
            else
                MainSlideCanvas.Spec = spec;
        }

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
            DisposeNdiOutputs();
        }

        private async void OnActiveSlideChanged(Slide? slide)
        {
            int myGeneration = System.Threading.Interlocked.Increment(ref _transitionGeneration);
            // Ahead of the logo lookup below: the lyrics do not wait for it. Same fade length as the main slides.
            _lyricsOutput?.Show(slide, TimeSpan.FromMilliseconds(
                _vm?.Playlist?.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120));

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

            if (MotionBackgroundService.IsCurrentlyTransitioning)
            {
                // Phase 1: fade out old text in sync with the outgoing video.
                ShowSlide(null, MotionBackgroundService.CrossFadeOutDuration);

                // Wait until the new video begins its fade-in.
                await MotionBackgroundService.IsTransitioning
                    .Where(v => !v)
                    .FirstAsync()
                    .Timeout(TimeSpan.FromSeconds(10))
                    .Catch(Observable.Return(false));
                if (myGeneration != _transitionGeneration) return;

                // Phase 2: fade in new text in sync with the incoming video.
                ShowSlide(spec, MotionBackgroundService.CrossFadeInDuration);
            }
            else
            {
                // No video cross-fade — use the user's slide transition duration.
                ShowSlide(spec, TimeSpan.FromMilliseconds(_vm?.Playlist.GetEffectiveTransitionDurationMs(_vm.Playlist.SelectedItem) ?? 120));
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
            // During app shutdown the close must go through: suppressing it keeps the process alive.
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
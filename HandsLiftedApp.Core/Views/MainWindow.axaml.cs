using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using ReactiveUI.Avalonia.Reactive;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Models.UI;
using HandsLiftedApp.Utils;
using HandsLiftedApp.Views.App;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Views;

public partial class MainWindow : ReactiveWindow<MainViewModel>
{
    private CancellationTokenSource? _toastCts;

    /// <summary>Shows a brief non-modal overlay; a newer toast replaces the current one and restarts the timer.</summary>
    private async void ShowToast(ToastMessage toast)
    {
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();

        ToastText.Text = toast.Text;
        ToastHost.Opacity = 1;
        try
        {
            await Task.Delay(toast.DurationMs, cts.Token);
            ToastHost.Opacity = 0;
        }
        catch (TaskCanceledException)
        {
            // replaced by a newer toast, which owns the opacity now
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        
        Win10DropshadowWorkaround.Register(this);

        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaTitleBarHeightHint = 0;
            ExtendClientAreaToDecorationsHint = false;
        }

        // When the window is activated, registers a handler for the ShowOpenFileDialog interaction.
        this.WhenActivated(d => d(ViewModel.ShowOpenFileDialog.RegisterHandler(ShowOpenFileDialog)));

        MessageBus.Current.Listen<MessageWindowViewModel>().Subscribe(mwvm =>
        {
            Shade.IsVisible = true;
            MessageWindow mw = new MessageWindow() { DataContext = mwvm };
            mw.Closed += (object? sender, EventArgs e) =>
            {
                Shade.IsVisible = false;
                IsEnabled = true;
            };
            IsEnabled = false;
            mw.ShowDialog(this);
        });

        MessageBus.Current.Listen<ToastMessage>()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(ShowToast);

        MessageBus.Current.Listen<ShowUnsavedChangesConfirmationAction>().Subscribe(async action =>
        {
            UnsavedChangesConfirmationWindow window = new();
            Shade.IsVisible = true;
            IsEnabled = false;
            await window.ShowDialog(this);
            IsEnabled = true;
            Shade.IsVisible = false;
            action.TaskCompletionSource.SetResult(window.Result);
        });

        MessageBus.Current.Listen<MainWindowMessage>().Subscribe(async mwvm =>
        {
            Window wnd;
            switch (mwvm.Action)
            {
                case ActionType.AboutWindow:
                    wnd = new AboutWindow();
                    Shade.IsVisible = true;
                    wnd.Closed += (object? sender, EventArgs e) =>
                    {
                        Shade.IsVisible = false;
                        IsEnabled = true;
                    };
                    IsEnabled = false;
                    wnd.ShowDialog(this);
                    break;
                case ActionType.WelcomeWindow:
                    WelcomeWindow welcomeWindow = new() { DataContext = new WelcomeWindowViewModel(this.DataContext as MainViewModel) };
                    welcomeWindow.ShowDialog(this);
                    break;
                case ActionType.CloseWindow:
                    Close();
                    break;
            }
        });

        MessageBus.Current.Listen<NewPlaylistAction>().Subscribe(async _ =>
        {
            await HandleNewPlaylist();
        });

        MessageBus.Current.Listen<MainWindowModalMessage>()
            .Subscribe(x =>
            {
                if (x.Window.IsVisible)
                    return;
                
                if (x.ShowAsDialog)
                    Shade.IsVisible = true;

                //TODO do not always want to set DataContext if object has set it itself
                if (x.Window.DataContext == null)
                    x.Window.DataContext = x.DataContext ?? this.DataContext;

                x.Window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                x.Window.Closed += (object? sender, EventArgs e) => { Shade.IsVisible = false; };

                if (x.ShowAsDialog)
                {
                    this.IsEnabled = false;
                    x.Window.ShowDialog(this);
                    this.IsEnabled = true;
                }
                else
                    x.Window.Show(this);
            });

        this.Loaded += (e, s) =>
        {
            if (DataContext is MainViewModel vm)
            {
                if (vm.settings.LastWindowState != null)
                {
                    WindowState = (WindowState)vm.settings.LastWindowState;
                }

                if (!Debugger.IsAttached && !Environment.MachineName.Contains("JEREMY") && !Globals.Instance.AppPreferences.OnTheEdge)
                {
                    ThisIsATestBuildWarningWindow warningWindow = new();
                    warningWindow.ShowDialog(this);
                }

            }
        };

        this.Closing += MainWindow_Closing;

        // Editor/dialog windows are separate Windows; when one closes, focus returns here. Cheap
        // catch-all for "editor window closed" (no-op if nothing changed on disk).
        this.Activated += (_, _) =>
        {
            if (DataContext is MainViewModel activatedVm) activatedVm.AutoSaveNow("window activated");
        };

        this.GetObservable(WindowStateProperty)
            .Subscribe(v =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.settings.LastWindowState = v;
                }
            });
        //
        SubscribeToWindowState();

        // HACK for Windows 10 drop shadows 
        this.Loaded += (e, s) => { updateWin32Border(this.WindowState); };

        this.GetObservable(WindowStateProperty)
            .Subscribe(v => { updateWin32Border(v); });
    }

    private void updateWin32Border(WindowState v)
    {
        if (v != WindowState.Maximized && OperatingSystem.IsWindows())
        {
            var margins = new Win32.MARGINS
            {
                cyBottomHeight = 1,
                cxRightWidth = 1,
                cxLeftWidth = 1,
                cyTopHeight = 1
            };

            Win32.DwmExtendFrameIntoClientArea(this.TryGetPlatformHandle().Handle, ref margins);
        }
    }

    private void SubscribeToWindowState()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // `this` (MainWindow) is itself the host window, so no VisualRoot lookup is
        // needed. Avalonia 12's compositor rework made `VisualRoot` resolve to an
        // internal TopLevelHost wrapper rather than the Window subclass, which broke
        // the previous `(Window)this.VisualRoot` cast with an InvalidCastException.
        // The Maximized-state 7px padding this used to apply compensated for a Win32-native-chrome
        // quirk where a maximized window overflowed slightly past the monitor edges. Avalonia 12's
        // drawn decorations (WindowDrawnDecorations) already inset maximized content correctly, so
        // the compensation is no longer needed — it was showing as an unwanted thick border around
        // the content only while maximized.
        this.Padding = new Thickness(0, 0, 0, 0);
    }

    bool _isConfirmedExiting = false;

    public async void ExitApp()
    {
        if (this.DataContext is MainViewModel vm)
        {
            // with auto-save on this clears the dirty bit, so the prompt below is skipped
            vm.AutoSaveNow("exit");
            // don't trust the flag for a data-loss decision: re-derive it (matters with auto-save off)
            vm.Playlist.DirtyTracker.Refresh();

            // feature: unsaved changes dirty bit
            var isPlaylistEmpty = (vm.Playlist.Title.Length == 0 && vm.Playlist.Items.Count == 0);
            if (vm.Playlist.IsDirty && !isPlaylistEmpty)
            {
                var confirmation = new ShowUnsavedChangesConfirmationAction();
                MessageBus.Current.SendMessage(confirmation);
                var result = await confirmation.TaskCompletionSource.Task;

                switch (result)
                {
                    case UnsavedChangesConfirmationWindow.DialogResult.Save:
                        if (vm.Playlist.PlaylistFilePath == null)
                        {
                            // give user chance to pick save file path
                            var filePath = await PlaylistSaveService.ShowSaveAsDialog(this, vm.Playlist);
                            if (filePath != null)
                            {
                                // update MRU list
                                MessageBus.Current.SendMessage(new UpdateLastOpenedPlaylistAction() {FilePath = filePath});
                            }
                            else
                            {
                                // user canceled save dialog, abort application exit
                                return;
                            }
                        }
                        // do save
                        if (vm.Playlist.PlaylistFilePath != null)
                        {
                            PlaylistDocumentService.SaveDocument(vm.Playlist);
                        }
                        break;
                    case UnsavedChangesConfirmationWindow.DialogResult.Discard:
                        break;
                    case UnsavedChangesConfirmationWindow.DialogResult.Cancel:
                        // abort application exit
                        return;
                }
            }
        }

        _isConfirmedExiting = true;

        if (Application.Current.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktopLifetime)
        {
            App.ExitApplication(desktopLifetime, this);
        }
        else
        {
            MainWindow hostWindow = (MainWindow)this.VisualRoot;
            hostWindow.Close();
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isConfirmedExiting)
        {
            e.Cancel = true;

            MessageBus.Current.SendMessage(new MainWindowModalMessage(new ExitConfirmationWindow()
                { parentWindow = this }));
        }
    }

    private async Task ShowOpenFileDialog(
        IInteractionContext<FilePickerOpenOptions?, IReadOnlyList<IStorageFile>?> interaction)
    {
        try
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(interaction.Input ??
                new FilePickerOpenOptions
                {
                    AllowMultiple = true
                });
            interaction.SetOutput(files);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error opening file");
            interaction.SetOutput(null);
        }
    }

    private void TopLevel_OnOpened(object? sender, EventArgs e)
    {
        // Slide thumbnails are rendered at (roughly) the pixel size they are shown at; that depends on display scaling.
        ThumbnailRenderSize.Start(RenderScaling);
        ScalingChanged += (_, _) => ThumbnailRenderSize.UpdateRenderScaling(RenderScaling);

        if (DataContext is MainViewModel vm)
        {
            vm.OnMainWindowOpened();
        }
    }

    public async Task HandleNewPlaylist()
    {
        if (this.DataContext is MainViewModel vm)
        {
            vm.AutoSaveNow("new playlist");
            vm.Playlist.DirtyTracker.Refresh();

            // prompt user to save any unsaved changes
            var isPlaylistEmpty = (vm.Playlist.Title.Length == 0 && vm.Playlist.Items.Count == 0);
            if (vm.Playlist.IsDirty && !isPlaylistEmpty)
            {
                var confirmation = new ShowUnsavedChangesConfirmationAction();
                MessageBus.Current.SendMessage(confirmation);
                var result = await confirmation.TaskCompletionSource.Task;

                switch (result)
                {
                    case UnsavedChangesConfirmationWindow.DialogResult.Save:
                        if (vm.Playlist.PlaylistFilePath == null)
                        {
                            // give user chance to pick save file path
                            var filePath = await PlaylistSaveService.ShowSaveAsDialog(this, vm.Playlist);
                            if (filePath != null)
                            {
                                // update MRU list
                                MessageBus.Current.SendMessage(new UpdateLastOpenedPlaylistAction() {FilePath = filePath});
                            }
                            else
                            {
                                // user canceled save dialog, abort new playlist creation
                                return;
                            }
                        }
                        // do save
                        if (vm.Playlist.PlaylistFilePath != null)
                        {
                            PlaylistDocumentService.SaveDocument(vm.Playlist);
                        }
                        break;
                    case UnsavedChangesConfirmationWindow.DialogResult.Discard:
                        break;
                    case UnsavedChangesConfirmationWindow.DialogResult.Cancel:
                        // abort new playlist creation
                        return;
                }
            }

            // proceed with creating new playlist
            try
            {
                // create a new empty playlist
                // Dispose the outgoing playlist so its subscriptions and its items' render
                // resources (bitmaps, mpv event subscriptions) are released now rather than
                // whenever finalizers happen to run.
                vm.Playlist.Dispose();
                // Designs must point at the app-level theme library (Globals.OnStartup and the
                // open-playlist handler do the same); otherwise the new playlist is cut off from it.
                vm.Playlist = new PlaylistInstance { Designs = Globals.Instance.SlideThemeLibrary.Themes };
                vm.Playlist.DirtyTracker.MarkPristine();
            }
            catch (Exception ex)
            {
                MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    { Title = "Failed to create new playlist :(", Content = $"{ex.Message}" });
                Log.Error(ex, "[DOC] Failed to create new playlist");
            }
        }
    }
}
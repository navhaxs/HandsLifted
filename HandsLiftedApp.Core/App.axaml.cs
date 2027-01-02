using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.ViewModels;
using Newtonsoft.Json;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core;

public partial class App : Application
{
#if DEBUG
    // AttachDeveloperTools() throws if called twice in one process. The app only initialises once,
    // but headless UI tests (HandsLiftedApp.UiTests) re-create the Application per test.
    private static bool _developerToolsAttached;
#endif

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Slide thumbnails (HandsLiftedApp.Controls) reach the marks through this seam: Controls cannot reference Core.
        HandsLiftedApp.Controls.Behaviours.SlideMarkHost.Current = HandsLiftedApp.Core.Models.UI.SlideMarks.Instance;
#if DEBUG
        if (!_developerToolsAttached)
        {
            _developerToolsAttached = true;
            this.AttachDeveloperTools();
        }
#endif
    }

    public static void ExitApplication(IApplicationLifetime? applicationLifetime, Window sender)
    {
        if (applicationLifetime is IClassicDesktopStyleApplicationLifetime desktopLifetime)
        {
            // this will close *all windows*
            foreach (var window in desktopLifetime.Windows.ToList())
            {
                if (window != sender)
                {
                    try
                    {
                        window.Close();
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Error closing window {WindowType}", window.GetType().Name);
                    }
                }
            }
            Globals.Instance.OnShutdown();
            desktopLifetime.Shutdown();
        }
    }

    /// <summary>
    /// Warns when the configured media library folder cannot be reached (e.g. a network mount that is
    /// not connected). The check runs off the UI thread: Directory.Exists on a dead share can block
    /// for tens of seconds.
    /// </summary>
    private static async Task WarnIfMediaLibraryUnavailableAsync(Window owner)
    {
        try
        {
            var path = Globals.Instance.AppPreferences?.MediaLibraryPath;
            if (string.IsNullOrWhiteSpace(path)) return;

            var exists = await Task.Run(() => Directory.Exists(path));
            if (exists) return;

            Serilog.Log.Warning("Media library folder [{Path}] is not available", path);
            await new HandsLiftedApp.Views.App.MessageWindow
            {
                DataContext = new HandsLiftedApp.Core.Models.UI.MessageWindowViewModel
                {
                    Title = "Media Library not found",
                    Content = $"The Media Library folder could not be reached:\n\n{path}\n\n" +
                              "If it is on a network drive, check that the drive is connected, then restart " +
                              "VisionScreens. Media, fonts and themes stored there will be unavailable until then."
                }
            }.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Media library availability check failed");
        }
    }

    /// <summary>Shows one dialog for every init failure not yet shown. Not awaited: it must not hold up startup.</summary>
    private static void ShowStartupIssues(Window owner)
    {
        if (StartupIssues.BuildWarning(StartupIssues.TakeUnshown()) is not { } warning) return;
        _ = new HandsLiftedApp.Views.App.MessageWindow
        {
            DataContext = new HandsLiftedApp.Core.Models.UI.MessageWindowViewModel
            {
                Title = warning.Title,
                Content = warning.Message
            }
        }.ShowDialog(owner);
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        if (Design.IsDesignMode)
        {
            return;
        }

        // UseReactiveUI installed a scheduler that always posts (see ImmediateAvaloniaScheduler). Replace it before
        // anything captures it.
        RxSchedulers.MainThreadScheduler = ImmediateAvaloniaScheduler.Instance;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            
            desktop.Exit += (_, __) =>
            {
                Globals.Instance.SaveAppPreferences();
            };
            
            SplashWindow splashScreen = new();
            desktop.MainWindow = splashScreen;
            try {
                // Brief minimum splash display so it doesn't just flash - not meant to pad out
                // startup (OnStartup below already takes noticeably longer than this on its own).
                await Task.Delay(300);
                Globals.Instance.OnStartup(ApplicationLifetime);
                // Keep the splash up until the song index is built, so the first playlist load can resolve every song.
                await Globals.Instance.MainViewModel.LibraryViewModel.WaitForSongIndexesAsync(TimeSpan.FromSeconds(60));

                var welcome = new WelcomeWindow
                {
                    DataContext = new WelcomeWindowViewModel(Globals.Instance.MainViewModel)
                };
                desktop.MainWindow = welcome;
                welcome.Show();

                ShowStartupIssues(welcome);
                // Issues that surface after startup (e.g. NDI, created when the projector opens).
                StartupIssues.Reported += _ => Dispatcher.UIThread.Post(() =>
                    ShowStartupIssues(desktop.Windows.FirstOrDefault(w => w.IsActive) ?? welcome));

                _ = WarnIfMediaLibraryUnavailableAsync(welcome);
            }
            catch (TaskCanceledException) {
            }
            splashScreen.Close();
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView
            {
                DataContext = Globals.Instance.MainViewModel
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
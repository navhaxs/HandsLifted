using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.ViewModels;
using Newtonsoft.Json;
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

    public override async void OnFrameworkInitializationCompleted()
    {
        if (Design.IsDesignMode)
        {
            return;
        }
        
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
                
                var welcome = new WelcomeWindow
                {
                    DataContext = new WelcomeWindowViewModel(Globals.Instance.MainViewModel)
                };
                desktop.MainWindow = welcome;
                welcome.Show();

                if (Globals.Instance.StartupWarning is { } warning)
                {
                    // Not awaited: the dialog must not hold up the rest of startup.
                    _ = new HandsLiftedApp.Views.App.MessageWindow
                    {
                        DataContext = new HandsLiftedApp.Core.Models.UI.MessageWindowViewModel
                        {
                            Title = warning.Title,
                            Content = warning.Message
                        }
                    }.ShowDialog(welcome);
                }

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
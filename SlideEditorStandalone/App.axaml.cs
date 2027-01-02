using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views;

namespace SlideEditorStandalone;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Globals.Instance.OnStartup(ApplicationLifetime);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {

            // PlaylistInstance x = Globals.Instance.MainViewModel.Playlist;
            // var window = new SongEditorWindow() { DataContext = new SongEditorViewModel(new SongItemInstance(x), x) };
            var window = new MainWindow() { DataContext = new ExampleMediaGroupItemInstance() { }};

            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
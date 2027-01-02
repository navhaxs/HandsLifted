using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HandsLiftedApp.Core.Controller;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views.Setup;
using HandsLiftedApp.Views.Editor;
using ReactiveUI.Reactive;
using Serilog;
using System;
using HandsLiftedApp.Core.Utils;

namespace HandsLiftedApp.Core.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();

        RestorePaneWidths();
        WirePaneWidthPersistence();

        this.AttachedToVisualTree += (sender, args) =>
        {
            var window = TopLevel.GetTopLevel(this);
            window.KeyDown += MainWindow_KeyDown;
        };

        // handledEventsToo: GridSplitter (a Thumb) may mark pointer events handled while dragging.
        LibrarySplitter.AddHandler(InputElement.DoubleTappedEvent, LibrarySplitter_DoubleTapped, handledEventsToo: true);

        LibraryToggleButton.Click += (object? sender, RoutedEventArgs e) =>
        {
            if (this.DataContext is MainViewModel vm)
            {
                bool forceVisible = vm.BottomLeftPanelSelectedTabIndex != 0;
                vm.BottomLeftPanelSelectedTabIndex = 0;
                ToggleBottomPanel(forceVisible);
            }

            DesignerToggleButton.IsChecked = false;
            TransitionsToggleButton.IsChecked = false;
        };
        DesignerToggleButton.Click += (object? sender, RoutedEventArgs e) =>
        {
            if (this.DataContext is MainViewModel vm)
            {
                bool forceVisible = vm.BottomLeftPanelSelectedTabIndex != 1;
                vm.BottomLeftPanelSelectedTabIndex = 1;
                ToggleBottomPanel(forceVisible);
            }

            LibraryToggleButton.IsChecked = false;
            TransitionsToggleButton.IsChecked = false;
        };
    }

    // Double-click the library splitter: shortcut to a library pane 60% of the view's height.
    private const double LibraryShortcutFraction = 0.6;

    private void LibrarySplitter_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (!isLibraryVisible)
        {
            return;
        }

        var rows = DockedLibraryWrapper.RowDefinitions;
        double total = DockedLibraryWrapper.Bounds.Height;
        double fixedRows = rows[1].Height.Value + rows[3].Height.Value;
        // Keep the content row at its MinHeight, or the grid would overflow.
        double maxLibrary = Math.Max(0, total - fixedRows - rows[0].MinHeight);
        double target = Math.Min(total * LibraryShortcutFraction, maxLibrary);
        if (target <= 0)
        {
            return;
        }

        rows[2].Height = new GridLength(target);
        e.Handled = true;
    }

    bool isLibraryVisible = false;
    GridLength lastLibraryContentGridLength = new GridLength(260);
    GridLength lastLibrarySplitterGridLength = new GridLength(0);

    private ColumnDefinition NavPaneColumnDefinition => NavAreaGrid.ColumnDefinitions[0];
    private ColumnDefinition LivePaneColumnDefinition => RootContentGrid.ColumnDefinitions[2];

    private void RestorePaneWidths()
    {
        if (Design.IsDesignMode || Globals.Instance.AppPreferences == null)
        {
            return;
        }

        var prefs = Globals.Instance.AppPreferences;
        NavPaneColumnDefinition.Width = new GridLength(prefs.MainNavPaneWidth);
        LivePaneColumnDefinition.Width = new GridLength(prefs.MainLivePaneWidth);
    }

    private void WirePaneWidthPersistence()
    {
        if (Design.IsDesignMode)
        {
            return;
        }

        NavPaneColumnDefinition.PropertyChanged += (_, e) =>
        {
            if (e.Property == ColumnDefinition.WidthProperty && Globals.Instance.AppPreferences != null)
            {
                Globals.Instance.AppPreferences.MainNavPaneWidth = NavPaneColumnDefinition.Width.Value;
            }
        };

        LivePaneColumnDefinition.PropertyChanged += (_, e) =>
        {
            if (e.Property == ColumnDefinition.WidthProperty && Globals.Instance.AppPreferences != null)
            {
                Globals.Instance.AppPreferences.MainLivePaneWidth = LivePaneColumnDefinition.Width.Value;
            }
        };
    }


    private void ToggleBottomPanel(bool forceVisible = false)
    {
        if (forceVisible && isLibraryVisible)
        {
            // do nothing if already visible
            return;
        }

        if (isLibraryVisible)
        {
            lastLibraryContentGridLength = DockedLibraryWrapper.RowDefinitions[2].Height;
            lastLibrarySplitterGridLength = DockedLibraryWrapper.RowDefinitions[1].Height;
            DockedLibraryWrapper.RowDefinitions[2].Height = new GridLength(0);
            DockedLibraryWrapper.RowDefinitions[1].Height = new GridLength(0);
        }
        else
        {
            DockedLibraryWrapper.RowDefinitions[2].Height = lastLibraryContentGridLength;
            DockedLibraryWrapper.RowDefinitions[1].Height = lastLibrarySplitterGridLength;
        }

        isLibraryVisible = !isLibraryVisible;
    }

    private void MainWindow_KeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        var window = TopLevel.GetTopLevel(this);

        // if (!window.IsFocused)
        // {
        //     return;
        // }

        // TODO: if a textbox, datepicker etc is selected - then skip this func.
        var focusManager = TopLevel.GetTopLevel(this).FocusManager;
        var focusedElement = focusManager.GetFocusedElement();

        // A focused text box owns Ctrl+Z / Ctrl+Y for its own text; leave those alone.
        if (focusedElement is TextBox || focusedElement is DatePicker)
            return;

        if (DataContext is MainViewModel vm && TryHandleUndoRedoKey(vm, e))
            return;

        KeyboardSlideNavigation.OnKeyDown(e);
    }

    /// <summary>Ctrl+Z = undo; Ctrl+Y or Ctrl+Shift+Z = redo.</summary>
    private static bool TryHandleUndoRedoKey(MainViewModel vm, Avalonia.Input.KeyEventArgs e)
    {
        var ctrl = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Control) != 0;
        var shift = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0;
        var alt = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) != 0;
        if (!ctrl || alt) return false;

        if (e.Key == Avalonia.Input.Key.Z && !shift)
        {
            vm.Playlist.UndoStack.Undo();
        }
        else if (e.Key == Avalonia.Input.Key.Y || (e.Key == Avalonia.Input.Key.Z && shift))
        {
            vm.Playlist.UndoStack.Redo();
        }
        else
        {
            return false;
        }

        e.Handled = true;
        return true;
    }

    private async void TestButton_Clicked(object sender, RoutedEventArgs args)
    {
        if (this.DataContext is MainViewModel vm)
        {
            // vm.CurrentPlaylist.Playlist.Title = "Hello";
        }
    }

    private async void StartScreenButton_Clicked(object sender, RoutedEventArgs args)
    {
        MessageBus.Current.SendMessage(new MainWindowMessage(ActionType.WelcomeWindow));
    }

    private async void NewFileButton_Clicked(object sender, RoutedEventArgs args)
    {
        MessageBus.Current.SendMessage(new NewPlaylistAction());
    }

    private async void OpenFileButton_Clicked(object sender, RoutedEventArgs args)
    {
        // Get top level from the current control. Alternatively, you can use Window reference instead.
        var topLevel = TopLevel.GetTopLevel(this);

        // Start async operation to open the dialog.
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Playlist",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("XML Document") { Patterns = new[] { "*.xml" }, MimeTypes = new[] { "text/xml", "application/xml" } },
                FilePickerFileTypes.All
            }
        });

        if (files.Count >= 1)
        {
            // Open reading stream from the first file.
            // await using var stream = await files[0].OpenReadAsync();
            var filePath = files[0].Path.LocalPath;
            MessageBus.Current.SendMessage(new LoadPlaylistAction() {FilePath = filePath});
        }
    }

    private async void SaveFileButton_Clicked(object sender, RoutedEventArgs args)
    {
        SaveFile();
    }

    private void SaveFile()
    {
        if (this.DataContext is MainViewModel vm)
        {
            try
            {
                PlaylistDocumentService.SaveDocument(vm.Playlist);
                MessageBus.Current.SendMessage(new ToastMessage { Text = "Playlist saved" });
                MessageBus.Current.SendMessage(new UpdateLastOpenedPlaylistAction() {FilePath = vm.Playlist.PlaylistFilePath});
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to save document");
                MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    { Title = "Playlist Failed to Save :(", Content = $"{e.Message}" });
            }
        }
    }

    private async void SaveFileAsButton_Clicked(object sender, RoutedEventArgs args)
    {
        if (this.DataContext is MainViewModel vm)
        {
            await PlaylistSaveService.ShowSaveAsDialog(this, vm.Playlist);
            SaveFile();
        }
    }

    private void PlaylistInfoButton_Clicked(object sender, RoutedEventArgs e)
    {
        PlaylistInfoWindow playlistInfoWindow = new PlaylistInfoWindow() { DataContext = this.DataContext };
        playlistInfoWindow.Show();
    }

    private void CloseWindow(object sender, RoutedEventArgs e)
    {
        MessageBus.Current.SendMessage(new MainWindowMessage(ActionType.CloseWindow));
        // ((ClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current.ApplicationLifetime).Shutdown();
    }

    private void Slide_OnClick(object? sender, RoutedEventArgs e)
    {
        SlideDesignerWindow slideDesignerWindow = new SlideDesignerWindow() { DataContext = this.DataContext };
        slideDesignerWindow.Show();
    }

    private void About_OnClick(object? sender, RoutedEventArgs e)
    {
        MessageBus.Current.SendMessage(new MainWindowMessage(ActionType.AboutWindow));
    }

    private void Debug_OnClick(object? sender, RoutedEventArgs e)
    {
        DebugWindow debugWindow = new DebugWindow() { DataContext = this.DataContext };
        debugWindow.Show();
    }

    private void Setup_OnClick(object? sender, RoutedEventArgs e)
    {
        SetupWindow setupWindow = new SetupWindow();
        setupWindow.Show();
    }

}
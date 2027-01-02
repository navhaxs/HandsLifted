using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Core.Views.Setup;
using HandsLiftedApp.Views.App;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Views
{
    public partial class WelcomeWindow : Window
    {
        // flag indicating whether the user has selected an action that should result in opening the MainWindow
        private bool _openMainOnClose = false;

        public WelcomeWindow()
        {
            InitializeComponent();

            DateTime date = DateTime.Now;
            DayOfWeekString.Text = date.ToString("dddd");
            DateString.Text = date.ToString("d MMMM yyyy");
            GreetingText.Text = date.Hour < 12 ? "Good Morning" :
                date.Hour < 18 ? "Good Afternoon" : "Good Evening";

            Opened += (_, __) =>
            {
                if (RecentPlaylistsList.Items.Count > 0)
                {
                    void OnLayoutUpdated(object? s, EventArgs e)
                    {
                        if (RecentPlaylistsList.ContainerFromIndex(0) is ContentPresenter { Child: Control child })
                        {
                            RecentPlaylistsList.LayoutUpdated -= OnLayoutUpdated;
                            child.Focus();
                        }
                    }
                    RecentPlaylistsList.LayoutUpdated += OnLayoutUpdated;
                }
                else
                {
                    Dispatcher.UIThread.InvokeAsync(() => NewPlaylistButton.Focus(), DispatcherPriority.Input);
                }
            };

            this.Closed += (_, __) =>
            {
                if (_openMainOnClose)
                {
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                        desktopLifetime)
                    {
                        // check if MainWindow already exists
                        if (desktopLifetime.Windows.FirstOrDefault(w => w is MainWindow) is MainWindow
                            existingMainWindow)
                        {
                            // bring existing MainWindow to front
                            existingMainWindow.Activate();
                        }
                        else
                        {
                            // create a new MainWindow
                            var main = new MainWindow
                            {
                                DataContext = Globals.Instance.MainViewModel,
                                WindowState = WindowState.Normal
                            };

                            desktopLifetime.MainWindow = main;
                            main.Show();
                        }
                    }
                }
                else
                {
                    // no action was selected
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                        desktopLifetime)
                    {
                        // terminate the application if the MainWindow is not already open
                        var mainIsOpen = desktopLifetime.MainWindow is MainWindow { IsVisible: true };
                        if (!mainIsOpen)
                        {
                            App.ExitApplication(desktopLifetime, this);
                        }
                    }
                }
            };
        }

        private void LoadRecentPlaylistEntryCommand(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: WelcomeWindowViewModel.RecentPlaylistEntry recentPlaylistEntry })
            {
                OpenPlaylist(recentPlaylistEntry.FilePath);
            }
        }

        private void OpenPlaylist(string filePath, Action? onCancelled = null)
        {
            _openMainOnClose = true;

            // Shown over the main window, the current playlist may have unsaved changes, so this is an
            // ordinary load with its save prompt. Close first so the prompt is not stacked on this dialog.
            var isStartupLoad = Owner is not MainWindow;
            if (!isStartupLoad) Close();

            MessageBus.Current.SendMessage(new LoadPlaylistAction()
                { FilePath = filePath, IsStartupLoad = isStartupLoad, OnCancelled = onCancelled });

            if (isStartupLoad) Close();
        }

        private void NewClicked(object? sender, RoutedEventArgs e)
        {
            _openMainOnClose = true;
            MessageBus.Current.SendMessage(new NewPlaylistAction());
            Close();
        }

        private void SetUpClicked(object? sender, RoutedEventArgs e)
        {
            SetupWindow setupWindow = new SetupWindow();
            setupWindow.ShowDialog(this);
        }

        private void LibraryClicked(object? sender, RoutedEventArgs e)
        {
            LibraryWindow w = new LibraryWindow() { DataContext = Globals.Instance.MainViewModel };
            w.ShowDialog(this);
        }

        private async void ToolboxItem_Clicked(object? sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<ToolboxConversion>(tag, out var kind))
                return;

            var isPdf = kind == ToolboxConversion.PdfToPngs;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = isPdf ? "Select a PDF to convert" : "Select a PowerPoint file to convert",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(isPdf ? "PDF documents" : "PowerPoint presentations")
                        { Patterns = [isPdf ? "*.pdf" : "*.pptx"] }
                ]
            });
            if (files.Count == 0) return;
            var inputFile = files[0].Path.LocalPath;

            var startFolder = await StorageProvider.TryGetFolderFromPathAsync(
                Path.GetDirectoryName(inputFile) ?? "");
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select the folder to save into",
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            });
            if (folders.Count == 0) return;

            await new ConversionProgressWindow(kind, inputFile, folders[0].Path.LocalPath).ShowDialog(this);
        }

        private void ExitClicked(object? sender, RoutedEventArgs e)
        {
            if (Application.Current.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktopLifetime)
            {
                App.ExitApplication(desktopLifetime, this);
            }
        }

        private async Task OpenFileAsync()
        {
            var topLevel = GetTopLevel(this);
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
                OpenPlaylist(files[0].Path.LocalPath);
            }
        }

        private async void OpenFileButton_Clicked(object sender, RoutedEventArgs args) => await OpenFileAsync();

        // Avalonia's ContextMenu opens via ControlContextRequested, which passes
        // e.Source (the specific child under the cursor, not the Button) as the popup's
        // internal PlacementTarget - and writes it only to the Popup, never back to
        // ContextMenu.PlacementTarget. So that property can't be used to recover which
        // row was right-clicked. Capture it here instead, off the real event sender.
        private WelcomeWindowViewModel.RecentPlaylistEntry? _contextMenuEntry;

        private void RecentPlaylistButton_ContextRequested(object? sender, ContextRequestedEventArgs e)
        {
            _contextMenuEntry = (sender as Control)?.DataContext as WelcomeWindowViewModel.RecentPlaylistEntry;

            if (sender is not Button { ContextMenu: { } menu } row) return;
            row.Classes.Add("menu-open");

            void OnMenuClosed(object? s, RoutedEventArgs args)
            {
                menu.Closed -= OnMenuClosed;
                row.Classes.Remove("menu-open");
            }

            menu.Closed += OnMenuClosed;
        }

        private async void UseAsTemplate_Clicked(object? sender, RoutedEventArgs e)
        {
            var entry = _contextMenuEntry;
            if (entry is null) return;

            var dialog = new RenameDialog(entry.FileName, "New playlist from template", "Create")
            {
                Validate = title => PlaylistTemplateService.Validate(entry.FilePath, title)
            };
            await dialog.ShowDialog(this);
            if (dialog.ResultName is not { } newTitle) return;

            try
            {
                var filePath = PlaylistTemplateService.Create(entry.FilePath, newTitle);
                OpenPlaylist(filePath, onCancelled: () => File.Delete(filePath));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to create a playlist from template {FilePath}", entry.FilePath);
                await new MessageWindow
                {
                    DataContext = new MessageWindowViewModel()
                        { Title = "Failed to create new playlist :(", Content = ex.Message }
                }.ShowDialog(this);
            }
        }

        private void OpenFileLocation_Clicked(object? sender, RoutedEventArgs e)
        {
            var entry = _contextMenuEntry;
            if (entry is null) return;
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{entry.FilePath}\"");
            }
            catch
            {
                /* explorer unavailable or path invalid */
            }
        }

        private void RemoveFromRecents_Clicked(object? sender, RoutedEventArgs e)
        {
            var entry = _contextMenuEntry;
            if (entry is null) return;
            var vm = DataContext as WelcomeWindowViewModel;
            vm?.RecentPlaylists.Remove(entry);
            if (vm?._parent?.settings is { } s && s.RecentPlaylistFullPathsList is { } list)
            {
                s.RecentPlaylistFullPathsList = System.Array.FindAll(list, p => p != entry.FilePath);
            }
        }
    }
}
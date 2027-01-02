using System;
using System.IO;
using System.Xml.Serialization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Importer.OnlineSongLyrics;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Views.Editors.Song
{
    public partial class SongEditorControl : UserControl
    {
        public SongEditorControl()
        {
            InitializeComponent();
            // TODO TabControl.SelectedIndex = 0; if empty, else = 1
        }
        
        BrowserWindow? window;
        public void ImportFromOnline()
        {
            window = new();
            window.TextSelected += (e, text) =>
            {
                if (this.DataContext is SongEditorViewModel songEditorViewModel)
                {
                    songEditorViewModel.FreeTextEntryField = text;
                    songEditorViewModel.ParseAndLoadFromFreeText();
                }
            };
            window.Show();
            
        }
        
        public async void ImportFromFile()
        {
            // Get top level from the current control. Alternatively, you can use Window reference instead.
            var topLevel = TopLevel.GetTopLevel(this);

            // Start async operation to open the dialog.
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import Song",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Song files") { Patterns = new[] { "*.xml", "*.txt" } },
                    FilePickerFileTypes.All
                }
            });

            if (files.Count >= 1)
            {
                // Open reading stream from the first file.
                await using var stream = await files[0].OpenReadAsync();
                // Open reading stream from the first file.
                if (this.DataContext is SongEditorViewModel songEditorViewModel)
                {
                    SongItem? loaded = null;
                    try
                    {
                        if (files[0].Name.ToLower().EndsWith(".xml"))
                        {
                            XmlSerializer serializer = new XmlSerializer(typeof(SongItem));
                            loaded = (SongItem)serializer.Deserialize(stream);
                        }
                        else if (files[0].Name.ToLower().EndsWith(".txt"))
                        {
                            StreamReader reader = new StreamReader(stream);
                            string txt = reader.ReadToEnd();
                            loaded = SongImporter.CreateSongItemFromStringData(txt);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Error(e, "Failed to parse file: [{Name}]", files[0].Name);
                    }

                    if (loaded == null)
                    {
                        MessageBus.Current.SendMessage(new MessageWindowViewModel
                        {
                            Title = "Couldn't import that file",
                            Content = $"\"{files[0].Name}\" isn't a song file. Please choose a song .xml or .txt file."
                        });
                        return;
                    }

                    var newDraft = SongItemInstance.NewDraft(songEditorViewModel.Song.ParentPlaylist);
                    newDraft.Title = loaded.Title;
                    newDraft.Stanzas = loaded.Stanzas;
                    newDraft.SelectedArrangementId = loaded.SelectedArrangementId;
                    newDraft.Arrangements = loaded.Arrangements;
                    newDraft.Arrangement = loaded.Arrangement;
                    newDraft.Copyright = loaded.Copyright;
                    newDraft.Design = loaded.Design;
                    newDraft.StartOnTitleSlide = loaded.StartOnTitleSlide;
                    newDraft.EndOnBlankSlide = loaded.EndOnBlankSlide;

                    songEditorViewModel.Song = newDraft;
                    // songEditorViewModel.Song.ResetArrangement();
                    songEditorViewModel.Song.GenerateSlides();
                }
            }
        }

        private void ImportFromOnlineButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ImportFromOnline();
        }

        private void ImportFromFileButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ImportFromFile();
        }

        private async void BrowseMotionBackground_OnClick(object? sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            var videoFileType = new FilePickerFileType("Video Files")
            {
                Patterns = new[] { "*.mp4", "*.mov", "*.avi", "*.wmv", "*.mkv", "*.webm" }
            };

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Motion Background Video",
                AllowMultiple = false,
                FileTypeFilter = new[] { videoFileType }
            });

            if (files.Count >= 1)
            {
                var path = files[0].TryGetLocalPath();
                if (path != null && this.DataContext is SongEditorViewModel vm)
                {
                    vm.Song.MotionBackgroundVideoPath = path;
                }
            }
        }

        private void ClearMotionBackground_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is SongEditorViewModel vm)
            {
                vm.Song.MotionBackgroundVideoPath = null;
            }
        }
    }
}
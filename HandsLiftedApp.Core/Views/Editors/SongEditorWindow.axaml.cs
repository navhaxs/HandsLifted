using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Importer.OnlineSongLyrics;
using HandsLiftedApp.Models.UI;
using ReactiveUI;
using Serilog;
using Window = Avalonia.Controls.Window;

namespace HandsLiftedApp.Core.Views.Editors
{
    public partial class SongEditorWindow : Window
    {
        private const int ReflowToastMs = 8000;
        private CancellationTokenSource? _reflowToastCts;
        private SongEditorViewModel? _toastSource;

        /// <summary>Shows the "smart reflow applied" toast with its Undo button; a newer one restarts the timer.</summary>
        private async void ShowReflowToast()
        {
            _reflowToastCts?.Cancel();
            var cts = _reflowToastCts = new CancellationTokenSource();

            ReflowToast.IsHitTestVisible = true;
            ReflowToast.Opacity = 1;
            try
            {
                await Task.Delay(ReflowToastMs, cts.Token);
                HideReflowToast();
            }
            catch (TaskCanceledException)
            {
                // replaced by a newer toast, or dismissed by Undo
            }
        }

        private void HideReflowToast()
        {
            ReflowToast.Opacity = 0;
            ReflowToast.IsHitTestVisible = false;
        }

        private void ReflowToastUndo_OnClick(object? sender, RoutedEventArgs e)
        {
            _reflowToastCts?.Cancel();
            HideReflowToast();
            if (DataContext is SongEditorViewModel vm)
            {
                vm.UndoStack.Undo();
                // undoing a stanza edit raises no Song.PropertyChanged: refresh the free-text tab's copy
                vm.FreeTextEntryField = SongImporter.songItemToFreeText(vm.Song);
            }
        }

        public SongEditorWindow()
        {
            InitializeComponent();
            Closed += (_, _) => (DataContext as SongEditorViewModel)?.ReleaseUndo();
            DataContextChanged += (sender, args) =>
            {
                if (_toastSource != null) _toastSource.SmartReflowApplied -= ShowReflowToast;
                _toastSource = DataContext as SongEditorViewModel;
                if (_toastSource != null) _toastSource.SmartReflowApplied += ShowReflowToast;

                if (DataContext is SongEditorViewModel songEditorViewModel)
                {
                    songEditorViewModel.FreeTextEntryField = SongImporter.songItemToFreeText(songEditorViewModel.Song);

                    songEditorViewModel.WhenAnyValue(x => x.Song.Slides).Subscribe((slides) =>
                    {
                        songEditorViewModel.FreeTextEntryField =
                            SongImporter.songItemToFreeText(songEditorViewModel.Song);
                    });
                }
            };
        }

        /// <summary>
        /// Ctrl+Z = undo; Ctrl+Y or Ctrl+Shift+Z = redo, for this window's own history. A focused text box keeps
        /// its own Ctrl+Z (the resulting text change is then recorded here as an edit); the Undo/Redo buttons work regardless.
        /// </summary>
        protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || DataContext is not SongEditorViewModel vm) return;
            if (FocusManager?.GetFocusedElement() is TextBox) return;

            var ctrl = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Control) != 0;
            var shift = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0;
            var alt = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) != 0;
            if (!ctrl || alt) return;

            if (e.Key == Avalonia.Input.Key.Z && !shift) vm.UndoStack.Undo();
            else if (e.Key == Avalonia.Input.Key.Y || (e.Key == Avalonia.Input.Key.Z && shift)) vm.UndoStack.Redo();
            else return;

            e.Handled = true;
        }

        public void AddToPlaylist_OnClick(object? sender, RoutedEventArgs args)
        {
            if (DataContext is SongEditorViewModel { ItemInsertIndex: not null, ItemInserted: false } songEditorViewModel)
            {
                if (songEditorViewModel.Song is SongItemInstance instance
                    && Globals.Instance.SongLibraryIndex.Resolve(instance.SongId) == null)
                {
                    DoSaveToLibrary(songEditorViewModel);
                    return;
                }

                Globals.Instance.MainViewModel.Playlist.Items.Insert(songEditorViewModel.ItemInsertIndex.Value, songEditorViewModel.Song);
                songEditorViewModel.ItemInserted = true;
                MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = songEditorViewModel.ItemInsertIndex.Value });
                Close();
            }
        }

        private void ResetArrangement_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is SongEditorViewModel songEditorViewModel)
            {
                songEditorViewModel.Song.ResetArrangement();
            }
        }

        private void GenerateSlides_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is SongEditorViewModel songEditorViewModel)
            {
                songEditorViewModel.Song.GenerateSlides();
            }
        }

        private void ReverseSyncButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is SongEditorViewModel songEditorViewModel)
            {
                songEditorViewModel.FreeTextEntryField = SongImporter.songItemToFreeText(songEditorViewModel.Song);
            }
        }
        
        private void New_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is SongEditorViewModel songEditorViewModel)
            {
                songEditorViewModel.Song = SongItemInstance.NewDraft(songEditorViewModel.Playlist);
            }
        }

        private void LoadFromText_OnClick(object? sender, RoutedEventArgs e)
        {
            SongEditorControl.ImportFromFile();
        }
        
        private void SaveAsXml_OnClick(object? sender, RoutedEventArgs e)
        {
            SaveXml();
        }

        private async void SaveXml()
        {
            // Get top level from the current control. Alternatively, you can use Window reference instead.
            var topLevel = TopLevel.GetTopLevel(this);

            // Start async operation to open the dialog.
            var xmlFileType = new FilePickerFileType("XML Document")
            {
                Patterns = new[] { "*.xml" },
                MimeTypes = new[] { "text/xml" }
            };
            
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Song XML File",
                FileTypeChoices = new[] { xmlFileType }

            });

            if (file != null)
            {
                if (this.DataContext is SongEditorViewModel songEditorViewModel)
                {
                    using (MemoryStream memoryStream = new MemoryStream())
                    {
                        using var writer = new StreamWriter(memoryStream, leaveOpen: true);

                        var settings = new XmlWriterSettings
                        {
                            NewLineChars = "\n",
                            NewLineHandling = NewLineHandling.Replace,
                            Indent = true,
                        };
                        using (XmlWriter xmlWriter = XmlWriter.Create(writer, settings))
                        {
                            XmlSerializer serializer = new XmlSerializer(typeof(SongItem));
                            SongItemInstance existing = (SongItemInstance)songEditorViewModel.Song;
                            // TODO: for *Instance classes implement an interface to convert to base class
                            SongItem x = new SongItem()
                            {
                                // Same reasoning as DoSaveToLibrary: the exported SongItem's own
                                // identity is the *song's* id (SongId), not the playlist item's UUID.
                                UUID = existing.SongId,
                                Title = existing.Title,
                                Arrangement = existing.Arrangement,
                                Arrangements = existing.Arrangements,
                                SelectedArrangementId = existing.SelectedArrangementId,
                                Stanzas = existing.Stanzas,
                                Copyright = existing.Copyright,
                                Design = existing.Design,
                                StartOnTitleSlide = existing.StartOnTitleSlide,
                                EndOnBlankSlide = existing.EndOnBlankSlide
                            };
                            serializer.Serialize(xmlWriter, x);
                        }

                        // serialization was successful - only now do we write to disk
                        await using var stream = await file.OpenWriteAsync();

                        // OpenWriteAsync may not truncate an existing file; stale trailing bytes would corrupt it.
                        stream.SetLength(0);
                        memoryStream.WriteTo(stream);
                    }
                }
            }
        }

        private async Task ShowOpenFileDialog(InteractionContext<Unit, string[]?> interaction)
        {
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    AllowMultiple = true
                });

                var fileNames = files.Select(f => f.TryGetLocalPath())
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Select(p => p!)
                    .ToArray();

                interaction.SetOutput(fileNames);
            }
            catch (Exception e)
            {
                Log.Error(e, "Error showing open file dialog");
                interaction.SetOutput(null);
            }
        }

        private void ImportFromOnline_OnClick(object? sender, RoutedEventArgs e)
        {
            SongEditorControl.ImportFromOnline();
        }

        private bool _closeConfirmed = false;

        private void Discard_OnClick(object? sender, RoutedEventArgs e)
        {
            _closeConfirmed = true;
            Close();
        }

        private void Save_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is SongEditorViewModel vm)
                DoSaveToLibrary(vm);
        }

        /// <summary>
        /// Save button for an already-attached (existing) library song. Unlike DoSaveToLibrary
        /// (which writes a brand-new file for a song not yet in the library), edits to an
        /// existing song already write through to disk automatically as they're made
        /// (SongItemInstance.NotifySharedSongChanged -> SongLibraryIndex.NotifyChanged), debounced
        /// by 500ms. This just flushes that pending write immediately so the user gets an explicit,
        /// confirmable save action instead of only relying on the debounce timer.
        /// </summary>
        private void SaveExisting_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is SongEditorViewModel { Song: { } song })
            {
                Globals.Instance.SongLibraryIndex.SaveNow(song.SongId);
            }

            _closeConfirmed = true;
            Close();
        }

        private void DoSaveToLibrary(SongEditorViewModel vm)
        {
            var dir = vm.SongLibrary?.Config.Directory;
            if (dir == null)
            {
                // vm.SongLibrary is null whenever the Add-Item dialog's active library isn't a
                // song library (not only when no song library is configured at all), so this
                // early return can silently swallow a user's explicit Save. Log it.
                Log.Warning(
                    "SongEditorWindow.DoSaveToLibrary: no song library directory available (vm.SongLibrary is null) — save aborted for song '{Title}'",
                    vm.Song?.Title);
                return;
            }

            var title = vm.Song.Title;
            if (string.IsNullOrWhiteSpace(title)) title = "Untitled";

            var invalidChars = Path.GetInvalidFileNameChars();
            var safeName = string.Concat(title.Select(c => invalidChars.Contains(c) ? '_' : c));
            var path = Path.Combine(dir, safeName + ".xml");

            using var memoryStream = new MemoryStream();
            using var writer = new StreamWriter(memoryStream, leaveOpen: true);
            var settings = new XmlWriterSettings
            {
                NewLineChars = "\n",
                NewLineHandling = NewLineHandling.Replace,
                Indent = true,
            };
            using (var xmlWriter = XmlWriter.Create(writer, settings))
            {
                var serializer = new XmlSerializer(typeof(SongItem));
                SongItemInstance existing = vm.Song;
                var x = new SongItem
                {
                    // The library song file's own identity is the *song's* id (SongId), not the
                    // playlist item's UUID.
                    UUID = existing.SongId,
                    Title = existing.Title,
                    Arrangement = existing.Arrangement,
                    Arrangements = existing.Arrangements,
                    SelectedArrangementId = existing.SelectedArrangementId,
                    Stanzas = existing.Stanzas,
                    Copyright = existing.Copyright,
                    Design = existing.Design,
                    StartOnTitleSlide = existing.StartOnTitleSlide,
                    EndOnBlankSlide = existing.EndOnBlankSlide
                };
                serializer.Serialize(xmlWriter, x);
            }

            try
            {
                // The library folder can be on a removable/network drive that isn't ready
                // (IOException "The device is not ready"), or otherwise unwritable.
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, memoryStream.ToArray());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error(ex, "SongEditorWindow.DoSaveToLibrary: failed to write song file {Path}", path);
                // Leave the editor open (and _closeConfirmed unset) so the user doesn't lose their work.
                _ = ShowSaveErrorAsync(path, ex.Message);
                return;
            }

            vm.Song.AttachToLibrary(path, dir);
            vm.SongLibrary!.TriggerRefresh();

            if (vm.ItemInsertIndex.HasValue && !vm.ItemInserted)
            {
                Globals.Instance.MainViewModel.Playlist.Items.Insert(vm.ItemInsertIndex.Value, vm.Song);
                vm.ItemInserted = true;
                MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = vm.ItemInsertIndex.Value });
            }

            _closeConfirmed = true;
            Close();
        }

        private async Task ShowSaveErrorAsync(string path, string reason)
        {
            var okButton = new Button
            {
                Content = "OK",
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                MinWidth = 80,
            };
            var dialog = new Window
            {
                Title = "Could not save song",
                Width = 460,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false,
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Spacing = 16,
                    Children =
                    {
                        new TextBlock
                        {
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                            Text = $"The song could not be saved to:\n{path}\n\n{reason}\n\n" +
                                   "Check that the drive is connected and available, then press Save again. " +
                                   "Your edits have not been lost.",
                        },
                        okButton,
                    }
                }
            };
            okButton.Click += (_, _) => dialog.Close();
            try
            {
                await dialog.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to show save-error dialog");
            }
        }

        protected override async void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (_closeConfirmed) return;

            if (DataContext is SongEditorViewModel { IsNewSongMode: true } vm)
            {
                bool hasEdits = !string.IsNullOrEmpty(vm.Song.Title) || vm.Song.Stanzas.Count > 0;
                if (!hasEdits) return;

                e.Cancel = true;

                var dialog = new NewSongUnsavedConfirmationWindow();
                await dialog.ShowDialog(this);

                switch (dialog.Result)
                {
                    case NewSongUnsavedConfirmationWindow.DialogResult.Save:
                        DoSaveToLibrary(vm);
                        break;
                    case NewSongUnsavedConfirmationWindow.DialogResult.Discard:
                        _closeConfirmed = true;
                        Close();
                        break;
                    // Cancel → window stays open
                }
            }
        }
    }
}
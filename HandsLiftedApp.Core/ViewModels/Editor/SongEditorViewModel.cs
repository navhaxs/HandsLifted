using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using ReactiveUI.Reactive;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

namespace HandsLiftedApp.Core.ViewModels.Editor
{
    public class SongEditorViewModel : ViewModelBase
    {
        private SongItemInstance _song;
        private ObservableAsPropertyHelper<string> _songEditorWindowTitle;
        public string SongEditorWindowTitle => _songEditorWindowTitle.Value;

        /// <summary>This editor window's own undo history (separate from the playlist's).</summary>
        public UndoStack UndoStack { get; } = new();

        private SongEditRecorder? _recorder;

        /// <summary>Groups everything done inside the scope into one undo step.</summary>
        public IDisposable BeginUndoStep(string description) =>
            _recorder?.BeginBatch(description) ?? new NoopScope();

        /// <summary>Stops watching the song (the editor window closed). Frees the song for playlist-level undo again.</summary>
        public void ReleaseUndo()
        {
            _recorder?.Dispose();
            _recorder = null;
        }

        private sealed class NoopScope : IDisposable
        {
            public void Dispose() { }
        }

        public SongItemInstance Song
        {
            get => _song;
            set
            {
                if (_song != null)
                    _song.PropertyChanged -= _song_PropertyChanged;

                var changedSong = !ReferenceEquals(_song, value);
                this.RaiseAndSetIfChanged(ref _song, value);
                _song.PropertyChanged += _song_PropertyChanged;

                // a different song (New / import from file): its history starts fresh
                if (changedSong)
                {
                    if (_recorder == null) _recorder = new SongEditRecorder(UndoStack, value);
                    else _recorder.Retarget(value);
                    UndoStack.Clear();
                }

                if (Globals.Instance.MainViewModel != null)
                {
                    this.RaiseAndSetIfChanged(ref _selectedSlideTheme, Globals.Instance.MainViewModel.Playlist.Designs.FirstOrDefault(d => d.Id == _song.Design, null), nameof(SelectedSlideTheme));
                }

            }
        }

        #region "add new song"
        
        private int? _itemInsertIndex = null;
        /// <summary>
        /// null == editing an existing item
        /// </summary>
        public int? ItemInsertIndex
        {
            get => _itemInsertIndex; set => this.RaiseAndSetIfChanged(ref _itemInsertIndex, value);
        }
        
        private bool _itemInserted = false;
        public bool ItemInserted
        {
            get => _itemInserted; set => this.RaiseAndSetIfChanged(ref _itemInserted, value);
        }

        public SongLibrary? SongLibrary { get; init; }

        public bool IsNewSongMode => SongLibrary != null;
        #endregion        

        private void _song_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // OnSongDataUpdateCommand();
            FreeTextEntryField = SongImporter.songItemToFreeText(Song);
        }

        public SongEditorViewModel(SongItemInstance song, PlaylistInstance playlistInstance)
        {
            OnClickCommand = ReactiveCommand.Create(RunTheThing);
            // SongDataUpdateCommand = ReactiveCommand.Create(OnSongDataUpdateCommand);

            // Playlist = (Design.IsDesignMode) ? new PlaylistInstance() : Globals.Instance.MainViewModel?.Playlist;
            Song = song;
            Playlist = playlistInstance; // song.ParentPlaylist;

            this.WhenAnyValue(x => x.SelectedSlideTheme)
                .Subscribe((BaseSlideTheme theme) =>
                {
                    if (theme != null)
                    {
                        Song.Design = theme.Id;
                    }
                });

            song.WhenAnyValue(x => x.Design)
                .Select(id => playlistInstance.Designs.FirstOrDefault(d => d.Id == id))
                .DistinctUntilChanged()
                .Subscribe(theme =>
                {
                    if (_selectedSlideTheme?.Id != theme?.Id)
                        this.RaiseAndSetIfChanged(ref _selectedSlideTheme, theme, nameof(SelectedSlideTheme));
                });
            
            _songEditorWindowTitle = this.WhenAnyValue(x => x.ItemInsertIndex,
                (int? idx) => idx == null ? "Song Editor" : "Add new song")
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.SongEditorWindowTitle);

            // whatever setting up the editor changed (theme picker sync, etc.) is not an edit
            UndoStack.Clear();
        }

        /// <summary>Re-splits every stanza's lyrics into slides (replacing existing breaks), as one undo step.</summary>
        public void ReflowLyrics(ReflowMode mode) => ReflowStanzas(Song.Stanzas.ToList(), mode);

        /// <summary>
        /// Raised after the automatic smart reflow that follows "Generate slides" / an online import changed some
        /// lyrics. The window offers an Undo (which reverts just that reflow, not the import).
        /// </summary>
        public event Action? SmartReflowApplied;

        private static string LfEndings(string? s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        /// <summary>Reflows the given stanzas as one undo step; no step is recorded when nothing changes. Returns whether anything changed.</summary>
        private bool ReflowStanzas(IReadOnlyCollection<SongStanza> stanzas, ReflowMode mode)
        {
            // Smart mode predicts autofit shrink from the song's real theme font (falls back to default-theme estimates)
            var metrics = SelectedSlideTheme != null ? ReflowMetrics.FromTheme(SelectedSlideTheme) : ReflowMetrics.Default;
            var changes = stanzas
                .Select(s => (Stanza: s, Reflowed: LyricReflow.Reflow(s.Lyrics, mode, metrics)))
                .Where(c => c.Reflowed != LfEndings(c.Stanza.Lyrics)) // pasted text carries CRLF; reflow writes LF: not a change by itself
                .ToList();
            if (changes.Count == 0) return false;

            using (BeginUndoStep("Reflow lyrics"))
            {
                foreach (var c in changes) c.Stanza.Lyrics = c.Reflowed;
            }

            // a stanza edit raises no Song.PropertyChanged, so refresh the free-text tab's copy explicitly
            FreeTextEntryField = SongImporter.songItemToFreeText(Song);
            return true;
        }

        public ReactiveCommand<Unit, Unit> OnClickCommand { get; }

        void RunTheThing()
        {
            Song.Stanzas.Add(new SongStanza(Guid.NewGuid(), "", ""));
        }

        private string _freeTextEntryField = "";

        public string FreeTextEntryField
        {
            get => _freeTextEntryField;
            set => this.RaiseAndSetIfChanged(ref _freeTextEntryField, value);
        }

        private BaseSlideTheme? _selectedSlideTheme;

        public BaseSlideTheme? SelectedSlideTheme
        {
            get => _selectedSlideTheme;
            set => this.RaiseAndSetIfChanged(ref _selectedSlideTheme, value);
        }

        public PlaylistInstance Playlist { get; init; }

        /// <summary>
        /// Applies the free-text box to the song ("Generate slides", online import), then smart-reflows the stanzas
        /// whose lyrics this changed, as its own undo step so the toast's Undo reverts only the reflow.
        /// </summary>
        public void ParseAndLoadFromFreeText()
        {
            List<SongStanza> touched;
            using (BeginUndoStep("Apply Lyrics Text"))
                touched = ApplyFreeText();

            if (touched.Count > 0 && ReflowStanzas(touched, ReflowMode.Smart))
                SmartReflowApplied?.Invoke();
        }

        /// <returns>The stanzas that are new or whose lyrics changed.</returns>
        private List<SongStanza> ApplyFreeText()
        {
            var touched = new List<SongStanza>();
            var songItemFromStringData = SongImporter.CreateSongItemFromStringData(FreeTextEntryField);
            List<string> matchingStanzas = new();
            foreach (var newStanza in songItemFromStringData.Stanzas)
            {
                matchingStanzas.Add(newStanza.Name);
                var firstOrDefault =
                    Song.Stanzas.FirstOrDefault(existingStanza =>
                        existingStanza.Name == newStanza.Name);

                if (firstOrDefault != null)
                {
                    if (LfEndings(firstOrDefault.Lyrics) != LfEndings(newStanza.Lyrics)) touched.Add(firstOrDefault);
                    firstOrDefault.Lyrics = newStanza.Lyrics;
                }
                else
                {
                    Song.Stanzas.Add(newStanza);
                    touched.Add(newStanza);
                }
            }

            var removedSongStanzas =
                Song.Stanzas.Where(existingStanza =>
                    !matchingStanzas.Contains(existingStanza.Name)).ToList();
            foreach (var removedSongStanza in removedSongStanzas)
            {
                Song.Stanzas.Remove(removedSongStanza);
                while (Song.Arrangement.Contains(removedSongStanza.Id))
                {
                    Song.Arrangement.Remove(removedSongStanza.Id);
                }
            }

            Song.Title = songItemFromStringData.Title;
            Song.Copyright = SongImporter.TrimSongSelectBoilerplate(songItemFromStringData.Copyright, dropSongNumber: true);

            Song.Arrangement.Clear();
            foreach (var sourceStanzaId in songItemFromStringData.Arrangement)
            {
                var sourceStanza =
                    songItemFromStringData.Stanzas.First(sourceStanza => sourceStanza.Id == sourceStanzaId);
                if (sourceStanza == null)
                {
                    continue;
                }

                var targetStanza =
                    Song.Stanzas.First(targetStanza => targetStanza.Name == sourceStanza.Name);
                if (targetStanza == null)
                {
                    continue;
                }

                Song.Arrangement.Add(targetStanza.Id);
            }

            if (Song.Arrangement.Count == 0)
            {
                Song.ResetArrangement();
            }

            return touched;
        }
    }
}
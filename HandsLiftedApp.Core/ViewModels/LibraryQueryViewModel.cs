using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.ViewModels
{
    public class LibraryQueryViewModel : ReactiveObject
    {
        private ObservableAsPropertyHelper<IEnumerable<LibraryItem>> _searchResults;
        private LibraryItem _selectedLibraryItem;
        private readonly List<Library> _libraries;

        private string _query;
        public string Query
        {
            get => _query;
            set => this.RaiseAndSetIfChanged(ref _query, value);
        }
        
        public LibraryItem SelectedLibraryItem
        {
            get => _selectedLibraryItem;
            set => this.RaiseAndSetIfChanged(ref _selectedLibraryItem, value);
        }

        private SongItem? _selectedSongItem;
        public SongItem? SelectedSongItem
        {
            get => _selectedSongItem;
            set => this.RaiseAndSetIfChanged(ref _selectedSongItem, value);
        }

        private ObservableAsPropertyHelper<LibraryItemPreviewViewModel> _selectedItemPreview;

        public LibraryItemPreviewViewModel SelectedLibraryItemPreview
        {
            get => _selectedItemPreview.Value;
        }

        public IEnumerable<LibraryItem> SearchResults => _searchResults.Value;

        /// <summary>True once a search has completed and found nothing (drives the "No results" message).</summary>
        public bool HasNoResults => SearchResults != null && !SearchResults.Any();

        private string _searchTerm;

        public string SearchTerm
        {
            get => _searchTerm;
            set => this.RaiseAndSetIfChanged(ref _searchTerm, value);
        }

        public SongLibrary? ActiveSongLibrary =>
            _libraries.OfType<SongLibrary>().FirstOrDefault();

        public SlideBlockLibrary? ActiveSlideBlockLibrary =>
            _libraries.OfType<SlideBlockLibrary>().FirstOrDefault();

        /// <summary>True when the selected library holds slide blocks (the pane then shows block previews, not songs).</summary>
        public bool IsSlideBlockLibrary => ActiveSlideBlockLibrary != null && ActiveSongLibrary == null;

        public bool IsSongLibrary => !IsSlideBlockLibrary;

        private SlideBlockItem? _selectedSlideBlock;

        /// <summary>The live, shared block behind the selected library row (slide block libraries only).</summary>
        public SlideBlockItem? SelectedSlideBlock
        {
            get => _selectedSlideBlock;
            set => this.RaiseAndSetIfChanged(ref _selectedSlideBlock, value);
        }

        public LibraryQueryViewModel()
        {
            var sampleItems = new List<LibraryItem>
            {
                new LibraryItem() { FullFilePath = @"C:\Songs\Amazing Grace.txt" },
                new LibraryItem() { FullFilePath = @"C:\Songs\How Great Thou Art.txt" },
                new LibraryItem() { FullFilePath = @"C:\Songs\10000 Reasons.txt" },
                new LibraryItem() { FullFilePath = @"C:\Songs\Great Is Thy Faithfulness.txt" },
                new LibraryItem() { FullFilePath = @"C:\Songs\In Christ Alone.txt" },
            };
            _searchResults = Observable.Return<IEnumerable<LibraryItem>>(sampleItems)
                .ToProperty(this, x => x.SearchResults);
            _selectedItemPreview = Observable.Return<LibraryItemPreviewViewModel>(null)
                .ToProperty(this, x => x.SelectedLibraryItemPreview);
            _libraries = new List<Library>();
            SelectedSongItem = new SongItem
            {
                Title = "Amazing Grace",
                Stanzas = new TrulyObservableCollection<SongStanza>
                {
                    new SongStanza(Guid.NewGuid(), "Verse 1", "Amazing grace, how sweet the sound\r\nThat saved a wretch like me\r\nI once was lost, but now am found\r\nWas blind, but now I see"),
                    new SongStanza(Guid.NewGuid(), "Chorus", "My chains are gone, I've been set free\r\nMy God, my Savior has ransomed me"),
                    new SongStanza(Guid.NewGuid(), "Verse 2", "'Twas grace that taught my heart to fear\r\nAnd grace my fears relieved"),
                }
            };
        }

        public LibraryQueryViewModel(List<Library> _libraries)
        {
            this._libraries = _libraries;

            _searchResults = LibrarySearch.Observe(this.WhenAnyValue(x => x.SearchTerm), _libraries)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.SearchResults);

            this.WhenAnyValue(x => x.SearchResults)
                .Subscribe(_ => this.RaisePropertyChanged(nameof(HasNoResults)));

            _selectedItemPreview = this
                .WhenAnyValue(x => x.SelectedLibraryItem)
                .Select(x => new LibraryItemPreviewViewModel(x))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.SelectedLibraryItemPreview);

            // Blocks resolve through the index (the same live object the playlists show), never by re-reading the file.
            this.WhenAnyValue(x => x.SelectedLibraryItem)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(item => SelectedSlideBlock =
                    item != null && IsSlideBlockLibrary ? ActiveSlideBlockLibrary!.Resolve(item) : null);

            this.WhenAnyValue(x => x.SelectedLibraryItem)
                .Where(item => item != null && !IsSlideBlockLibrary)
                .ObserveOn(RxSchedulers.TaskpoolScheduler)
                .Select(item => CreateItem.GenerateItem(item.FullFilePath) as SongItem)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(song => SelectedSongItem = song);
        }
    }
}
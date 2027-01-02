using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using HandsLiftedApp.Core.Models.Library;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.ViewModels.Search
{
    /// <summary>
    /// What a global search box and result list bind to. Knows nothing about its host: choosing a result is the
    /// view's event. Create one per "session" (e.g. per Add Item dialog): its first query rescans the media folders.
    /// </summary>
    public sealed class GlobalSearchViewModel : ReactiveObject, IDisposable
    {
        private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(100);

        private readonly GlobalLibrarySearch _search;
        private readonly CompositeDisposable _subscriptions = new();
        private bool _scanRequested;
        private bool _searched;

        public GlobalSearchViewModel(GlobalLibrarySearch search)
        {
            _search = search;

            this.WhenAnyValue(x => x.SearchTerm)
                .Skip(1)
                .Throttle(Debounce)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => Update(fromUser: true))
                .DisposeWith(_subscriptions);

            _search.ObserveChanges()
                .Throttle(Debounce)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => Update(fromUser: false))
                .DisposeWith(_subscriptions);
        }

        private string _searchTerm = "";

        public string SearchTerm
        {
            get => _searchTerm;
            set
            {
                if (_searchTerm == (value ?? "")) return;
                this.RaiseAndSetIfChanged(ref _searchTerm, value ?? "");
                this.RaisePropertyChanged(nameof(HasQuery));
                if (!HasQuery) Clear();
            }
        }

        public bool HasQuery => !string.IsNullOrWhiteSpace(SearchTerm);

        private IReadOnlyList<GlobalSearchResult> _results = Array.Empty<GlobalSearchResult>();

        public IReadOnlyList<GlobalSearchResult> Results
        {
            get => _results;
            private set => this.RaiseAndSetIfChanged(ref _results, value);
        }

        private GlobalSearchResult? _selectedResult;

        public GlobalSearchResult? SelectedResult
        {
            get => _selectedResult;
            set => this.RaiseAndSetIfChanged(ref _selectedResult, value);
        }

        private bool _isScanning;

        public bool IsScanning
        {
            get => _isScanning;
            private set => this.RaiseAndSetIfChanged(ref _isScanning, value);
        }

        private bool _hasNoResults;

        public bool HasNoResults
        {
            get => _hasNoResults;
            private set => this.RaiseAndSetIfChanged(ref _hasNoResults, value);
        }

        /// <summary>A chosen result's file is gone: re-read whatever listed it.</summary>
        public void Forget(GlobalSearchResult missing)
        {
            _search.Forget(missing);
            Update(fromUser: false);
        }

        /// <summary>Rescans the media folders.</summary>
        public void Refresh()
        {
            _ = _search.RefreshAsync();
            Update(fromUser: false);
        }

        private void Clear()
        {
            // An emptied box ends the search: the next one looks at the folders again (a box may live for hours).
            _scanRequested = false;
            _searched = false;
            SelectedResult = null;
            Results = Array.Empty<GlobalSearchResult>();
            HasNoResults = false;
        }

        private void Update(bool fromUser)
        {
            if (!HasQuery)
            {
                IsScanning = _search.IsScanning;
                return;
            }

            // Only typing starts a scan: doing it on change notifications would loop if a scan failed.
            if (fromUser && (!_scanRequested || !_search.IsCurrent))
            {
                _scanRequested = true;
                _ = _search.RefreshAsync();
            }

            IsScanning = _search.IsScanning;
            _searched |= fromUser;

            var results = _search.Search(SearchTerm);
            if (!results.SequenceEqual(Results))
            {
                // Read before replacing the list: a bound ListBox writes null back when its items change.
                var selected = SelectedResult?.FullPath;
                Results = results;
                SelectedResult = results.FirstOrDefault(r => r.FullPath == selected);
            }

            HasNoResults = _searched && Results.Count == 0 && !IsScanning;
        }

        public void Dispose() => _subscriptions.Dispose();
    }
}

using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Utils;
using NaturalSort.Extension;
using ReactiveUI.Reactive;
using Serilog;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using HandsLiftedApp.Importer.FileFormatConvertTaskData;
using HandsLiftedApp.Importer.PDF;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    public class PDFSlidesGroupItemInstance : PDFSlidesGroupItem, IItemInstance, IItemDirtyBit, IItemSyncable, ISlideHoldable, ISlideKeyed
    {
        public PlaylistInstance ParentPlaylist { get; set; }

        public event EventHandler ItemDataModified;

        private bool _IsBusy = false;

        public bool IsBusy
        {
            get => _IsBusy;
            set => this.RaiseAndSetIfChanged(ref _IsBusy, value);
        }
        
       private double _ImportProgress = -1;

        public double ImportProgress
        {
            get => _ImportProgress;
            set => this.RaiseAndSetIfChanged(ref _ImportProgress, value);
        }

        private DateTime? _lastSyncDateTime = null;

        public DateTime? LastSyncDateTime
        {
            get => _lastSyncDateTime;
            set => this.RaiseAndSetIfChanged(ref _lastSyncDateTime, value);
        }

        private BlankSlide _blankSlide = new();

        private static readonly object syncSlidesLock = new object();
        
        public PDFSlidesGroupItemInstance(PlaylistInstance parentPlaylist)
        {
            ParentPlaylist = parentPlaylist;
            _activeSlide = this.WhenAnyValue(x => x.SelectedSlideIndex, x => x.Slides, x => x.HeldSlide, (selectedSlideIndex, slides, held) =>
                {
                    // a slide held across a Sync stays live until the user navigates
                    if (held != null) return held;

                    try
                    {
                        if (selectedSlideIndex > -1 && selectedSlideIndex < slides.Count)
                        {
                            return slides.ElementAt(selectedSlideIndex);
                        }
                    }
                    catch (Exception _ignored)
                    {
                    }

                    return _blankSlide;
                })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.ActiveSlide);

            this.WhenAnyValue(
                i => i.Items,
                i => i.Title,
                i => i.AutoAdvanceTimer,
                i => i.SourcePresentationFile,
                i => i.SourceSlidesExportDirectory
            ).Subscribe(_ => { ItemDataModified?.Invoke(this, EventArgs.Empty); });

            // in-place edits (e.g. the auto-advance timer) that WhenAnyValue's reference de-dupe can't see
            ContentChanged += (_, _) => ItemDataModified?.Invoke(this, EventArgs.Empty);
        }

        public void GenerateSlides()
        {
            var x = new List<Slide>();
            foreach (var item in Items)
            {
                var generateMediaContentSlide = CreateItem.GenerateMediaContentSlide(item, this);
                x.Add(generateMediaContentSlide);
            }

            _Slides = x;

            this.RaisePropertyChanged(nameof(Slides));
        }

        public List<Slide> _Slides = new();
        public ObservableCollection<Slide> Slides => new(_Slides);

        private Slide? _heldSlide;

        public Slide? HeldSlide
        {
            get => _heldSlide;
            set => this.RaiseAndSetIfChanged(ref _heldSlide, value);
        }

        public int _selectedSlideIndex = -1;

        public int SelectedSlideIndex
        {
            get => _selectedSlideIndex;
            set => this.RaiseAndSetIfChanged(ref _selectedSlideIndex, value);
        }

        private ObservableAsPropertyHelper<Slide> _activeSlide;

        public Slide ActiveSlide
        {
            get => _activeSlide?.Value;
        }

        public void Sync()
        {
            if (IsBusy)
            {
                return;
            }

            IsBusy = true;
            ImportWorkerThread.priorityQueue.Add(new ImportWorkerThread.BackgroundWorkRequest()
            {
                Callback = () =>
                {
                    lock (syncSlidesLock)
                    {
                        try
                        {
                            string targetDirectory = ImportCacheService.GetFileImportCacheDirectory(SourcePresentationFile);

                            if (ImportCacheService.HasUsableCachedExports(targetDirectory))
                            {
                                // The cache directory is keyed by the PDF's content hash, so an
                                // already-populated directory can only hold this exact PDF's pages.
                                Log.Debug(
                                    "Reusing cached PDF exports for {SourceFile} from {TargetDirectory}",
                                    SourcePresentationFile, targetDirectory);
                            }
                            else
                            {
                                Log.Debug($"Importing PDF file: {SourcePresentationFile}");

                                ImportCacheService.BeginImport(targetDirectory);
                                var converted = PdfRasterizer.Convert(new ImportTask()
                                {
                                    InputFile = SourcePresentationFile,
                                    OutputDirectory = targetDirectory,
                                    ExportFileFormat = ImportTask.ExportFileFormatType.PNG
                                }, stats => OnProgressUpdate(stats.JobPercentage));

                                if (!converted)
                                    throw new InvalidOperationException("PDF conversion did not complete");
                                ImportCacheService.MarkImportComplete(targetDirectory);
                            }

                            ApplySlidesFromDirectory(targetDirectory);
                        }
                        catch (Exception e)
                        {
                            Log.Error(e, "Error importing PDF file");
                        }
                        IsBusy = false;
                    }
                }
            });
        }

        // keys of the current slides (see SlideIdentity), so the next Sync can tell which slide is which
        private List<string?>? _slideKeys;

        public IReadOnlyList<string?>? SlideKeys => _slideKeys;

        private readonly SlideKeyMap _slideKeyMap = new();

        public string? SlideKeyOf(GroupItem item) => _slideKeyMap.Get(item);

        internal void ApplySlidesFromDirectory(string targetDirectory)
        {
            var oldKeys = _slideKeys;
            var oldIndex = SelectedSlideIndex;
            SyncSlideHold.Begin(this, ParentPlaylist);
            var newItems = new TrulyObservableCollection<GroupItem>();
            var files = new List<string>();
            foreach (var convertedFilePath in Directory.GetFiles(targetDirectory)
                         .OrderBy(x => x, StringComparison.OrdinalIgnoreCase.WithNaturalSort()))
            {
                // Skip non-image files (e.g. intermediate PDFs left in the cache directory)
                var ext = Path.GetExtension(convertedFilePath).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;

                newItems.Add(new MediaItem() { SourceMediaFilePath = convertedFilePath });
                files.Add(convertedFilePath);
            }

            // PDF pages have no ids: slides are told apart by their image
            var newKeys = SlideIdentity.KeysFor(files, null);
            _slideKeys = newKeys;
            _slideKeyMap.Reset(newItems, newKeys);
            SlideIdentity.CarryHidden(this, newItems, newKeys, files);

            Items = newItems;

            Log.Debug($"Generating slides");
            GenerateSlides();

            SyncSlideHold.Follow(this, oldKeys, oldIndex, newKeys);

            Log.Debug($"Import OK");

            LastSyncDateTime = DateTime.Now;
        }

        private void OnProgressUpdate(double obj)
        {
            ImportProgress = (double)obj;
        }
    }
}
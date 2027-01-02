using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Importer.PowerPointLib;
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
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HandsLiftedApp.Importer.PDF;
using HandsLiftedApp.Importer.FileFormatConvertTaskData;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    public class PowerPointPresentationItemInstance : PowerPointPresentationItem, IItemInstance, IItemDirtyBit, IItemSyncable, ISlideHoldable, ISlideKeyed
    {
        public PlaylistInstance ParentPlaylist { get; set; }

        public event EventHandler ItemDataModified;

        private bool _IsBusy = false;

        public bool IsBusy
        {
            get => _IsBusy;
            set => this.RaiseAndSetIfChanged(ref _IsBusy, value);
        }

        private DateTime? _lastSyncDateTime = null;

        public DateTime? LastSyncDateTime
        {
            get => _lastSyncDateTime;
            set => this.RaiseAndSetIfChanged(ref _lastSyncDateTime, value);
        }

        private string? _lastSyncWarning;

        public string? LastSyncWarning
        {
            get => _lastSyncWarning;
            set => this.RaiseAndSetIfChanged(ref _lastSyncWarning, value);
        }

        private BlankSlide _blankSlide = new();

        private static readonly object syncSlidesLock = new object();

        public PowerPointPresentationItemInstance(PlaylistInstance parentPlaylist)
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
            if (IsBusy) return;
            IsBusy = true;
            LastSyncWarning = null;

            ImportWorkerThread.priorityQueue.Add(new ImportWorkerThread.BackgroundWorkRequest()
            {
                Callback = () =>
                {
                    if (PowerPointImportSettings.UseNativeInterop && OperatingSystem.IsWindows())
                        SyncViaNativeInterop();
                    else
                        SyncViaSyncfusion();
                }
            });
        }

        private void SyncViaSyncfusion()
        {
            lock (syncSlidesLock)
            {
                try
                {
                    string targetDirectory = ImportCacheService.GetFileImportCacheDirectory(SourcePresentationFile);

                    if (ImportCacheService.HasUsableCachedExports(targetDirectory))
                    {
                        // The cache directory is keyed by the presentation's content hash, so an
                        // already-populated directory can only hold this exact file's slides.
                        Log.Debug("Reusing cached PowerPoint exports for {SourceFile} from {TargetDirectory}",
                            SourcePresentationFile, targetDirectory);
                        ExtractEmbeddedVideos(targetDirectory);
                        ApplySlidesFromDirectory(targetDirectory);
                        IsBusy = false;
                        return;
                    }

                    ImportCacheService.BeginImport(targetDirectory);
                    Log.Debug($"Importing PowerPoint file (Syncfusion): {SourcePresentationFile}");
                    string convertedPdfPath = PresentationFileFormatConverter.Run(new ImportTask
                    {
                        InputFile = SourcePresentationFile,
                        OutputDirectory = targetDirectory,
                        ExportFileFormat = ImportTask.ExportFileFormatType.PDF
                    }, new ImportTaskReporter(stats => { }));

                    Log.Debug($"Converting PDF to slides: {SourcePresentationFile}");
                    var converted = PdfRasterizer.Convert(new ImportTask
                    {
                        InputFile = convertedPdfPath,
                        OutputDirectory = targetDirectory,
                        ExportFileFormat = ImportTask.ExportFileFormatType.PDF
                    });
                    if (!converted) throw new InvalidOperationException("PowerPoint page conversion did not complete");
                    ImportCacheService.MarkImportComplete(targetDirectory);

                    ExtractEmbeddedVideos(targetDirectory);

                    ApplySlidesFromDirectory(targetDirectory);
                }
                catch (Exception e)
                {
                    Log.Error(e, "Error importing PowerPoint file via Syncfusion");
                }
                IsBusy = false;
            }
        }

        [SupportedOSPlatform("windows")]
        private void SyncViaNativeInterop()
        {
            lock (syncSlidesLock)
            {
                try
                {
                    string targetDirectory = ImportCacheService.GetFileImportCacheDirectory(SourcePresentationFile);

                    if (ImportCacheService.HasUsableCachedExports(targetDirectory))
                    {
                        // The cache directory is keyed by the presentation's content hash, so an
                        // already-populated directory can only hold this exact file's slides.
                        Log.Debug("Reusing cached PowerPoint exports for {SourceFile} from {TargetDirectory}",
                            SourcePresentationFile, targetDirectory);
                        ExtractEmbeddedVideos(targetDirectory);
                        ApplySlidesFromDirectory(targetDirectory);
                        IsBusy = false;
                        return;
                    }

                    ImportCacheService.BeginImport(targetDirectory);
                    Log.Debug($"Importing PowerPoint file (native COM): {SourcePresentationFile}");

                    // Route through PDF (PowerPoint's SaveAs exporter) rather than Slide.Export("PNG"),
                    // which does not reliably use embedded fonts even when they render correctly on
                    // screen. ConvertPDF.Convert then rasterizes the same way the Syncfusion path does.
                    var result = NativePowerPointImportService.RunImport(
                        new ImportTask
                        {
                            InputFile = SourcePresentationFile,
                            OutputDirectory = targetDirectory,
                            ExportFileFormat = ImportTask.ExportFileFormatType.PDF
                        },
                        new ImportTaskReporter(stats =>
                        {
                            Log.Debug("Native import progress: {Pct}% - {Status}",
                                stats.JobPercentage, stats.StatusMessage);
                        }));

                    if (result.JobStatus != ImportStats.JobStatusEnum.CompletionSuccess)
                    {
                        Log.Error("Native PowerPoint import failed with status {Status}", result.JobStatus);
                        IsBusy = false;
                        return;
                    }

                    Log.Debug($"Converting PDF to slides: {SourcePresentationFile}");
                    var converted = PdfRasterizer.Convert(new ImportTask
                    {
                        InputFile = result.OutputFilePath,
                        OutputDirectory = targetDirectory,
                        ExportFileFormat = ImportTask.ExportFileFormatType.PDF
                    });
                    if (!converted) throw new InvalidOperationException("PowerPoint page conversion did not complete");
                    ImportCacheService.MarkImportComplete(targetDirectory);

                    ExtractEmbeddedVideos(targetDirectory);

                    ApplySlidesFromDirectory(targetDirectory);
                }
                catch (Exception e)
                {
                    Log.Error(e, "Error importing PowerPoint file via native interop");
                }
                IsBusy = false;
            }
        }

        internal static List<string> CollectSlideFilesInOrder(string targetDirectory)
        {
            var acceptedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg" };
            foreach (var videoExt in Constants.SUPPORTED_VIDEO)
            {
                acceptedExtensions.Add("." + videoExt);
            }

            return Directory.GetFiles(targetDirectory)
                .Where(f => acceptedExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(x => x, StringComparison.OrdinalIgnoreCase.WithNaturalSort())
                .ToList();
        }

        internal static string? ReadSyncWarnings(string targetDirectory)
        {
            var warningsFile = Path.Combine(targetDirectory, EmbeddedVideoExtractor.WarningsFileName);
            return File.Exists(warningsFile)
                ? string.Join(Environment.NewLine, File.ReadAllLines(warningsFile))
                : null;
        }

        private void ExtractEmbeddedVideos(string targetDirectory)
        {
            _shownSlideIds = null;
            try
            {
                var result = EmbeddedVideoExtractor.ExtractVideos(SourcePresentationFile, targetDirectory);
                _shownSlideIds = result.ShownSlideIds;

                ExternalVideoDownloader.DownloadPendingVideos(
                    result.PendingExternalVideos, result.ShownSlideCount, targetDirectory, result.Warnings);

                var warningsFile = Path.Combine(targetDirectory, EmbeddedVideoExtractor.WarningsFileName);

                if (result.Warnings.Count > 0)
                {
                    File.WriteAllLines(warningsFile, result.Warnings);
                }
                else if (File.Exists(warningsFile))
                {
                    File.Delete(warningsFile);
                }

                Log.Debug("Embedded video extraction for {SourceFile}: {VideoCount} video(s), {WarningCount} warning(s)",
                    SourcePresentationFile, result.SlideIndexToVideoFile.Count, result.Warnings.Count);
            }
            catch (Exception e)
            {
                Log.Warning(e,
                    "Embedded video extraction failed for {SourceFile}; slides will keep their static images",
                    SourcePresentationFile);
            }
        }

        // keys of the current slides (see SlideIdentity), so the next Sync can tell which slide is which
        private List<string?>? _slideKeys;

        public IReadOnlyList<string?>? SlideKeys => _slideKeys;

        private readonly SlideKeyMap _slideKeyMap = new();

        public string? SlideKeyOf(GroupItem item) => _slideKeyMap.Get(item);

        // PowerPoint slide ids of the last export (null/empty when unavailable, e.g. a legacy .ppt)
        private List<string>? _shownSlideIds;

        private void ApplySlidesFromDirectory(string targetDirectory)
        {
            var oldKeys = _slideKeys;
            var oldIndex = SelectedSlideIndex;
            SyncSlideHold.Begin(this, ParentPlaylist);
            var newItems = new TrulyObservableCollection<GroupItem>();
            var files = CollectSlideFilesInOrder(targetDirectory);
            foreach (var filePath in files)
            {
                newItems.Add(new MediaItem { SourceMediaFilePath = filePath });
            }

            var newKeys = SlideIdentity.KeysFor(files, _shownSlideIds);
            _slideKeys = newKeys;
            _slideKeyMap.Reset(newItems, newKeys);
            SlideIdentity.CarryHidden(this, newItems, newKeys, files);

            Items = newItems;
            LastSyncWarning = ReadSyncWarnings(targetDirectory);

            Log.Debug("Generating slides");
            GenerateSlides();

            SyncSlideHold.Follow(this, oldKeys, oldIndex, newKeys);

            Log.Debug("Import OK");
            LastSyncDateTime = DateTime.Now;
        }
    }
}
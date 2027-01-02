using System;
using System.Collections.Generic;
using System.IO;
using System.Reactive.Linq;
using System.Runtime.Serialization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Utils;
using ReactiveUI;
using Serilog;

namespace HandsLiftedApp.Core.ViewModels
{
    [KnownType(typeof(DisplayModel))]
    [DataContract]
    public class AppPreferencesViewModel : ReactiveObject
    {
        public AppPreferencesViewModel()
        {
            // this.WhenAnyValue(p => p.LogoGraphicFile)
            //     .Throttle(TimeSpan.FromMilliseconds(200), RxSchedulers.TaskpoolScheduler)
            //     .Subscribe(_ =>
            //     {
            //         if (LogoGraphicFile == "")
            //         {
            //             return;
            //         }
            //
            //         try
            //         {
            //             if (AssetLoader.Exists(new Uri(LogoGraphicFile)) || File.Exists(LogoGraphicFile))
            //             {
            //                 this.RaisePropertyChanged(nameof(LogoBitmap));
            //             }
            //         }
            //         catch (Exception e)
            //         {
            //             Log.Error(e, "Error loading logo");
            //         }
            //     });
            
            _logoBitmap = this.WhenAnyValue(p => p.LogoGraphicFile)
                .Throttle(TimeSpan.FromMilliseconds(200), RxSchedulers.TaskpoolScheduler)
                .SelectMany(async x =>
                {
                    if (string.IsNullOrEmpty(x))
                    {
                        return null;
                    }

                    try
                    {
                        if (File.Exists(x) || AssetLoader.Exists(new Uri(x)))
                        {
                            return await BitmapLoader.LoadBitmapAsync(x);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug("LogoGraphicFile read failed", ex);
                    }

                    return null;
                })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.LogoBitmap);
        }
        
        /// <summary>The preferences of an install that has none saved yet.</summary>
        internal static AppPreferencesViewModel CreateNew(string? dataDirOverride)
        {
            var preferences = new AppPreferencesViewModel();
            if (dataDirOverride != null)
            {
                preferences.MediaLibraryPath = Path.Combine(dataDirOverride, "Media");
                preferences.LibraryPath = Path.Combine(dataDirOverride, "Libraries");
            }

            return preferences;
        }

        private bool _onTheEdge;
        [DataMember]
        public bool OnTheEdge
        {
            get => _onTheEdge;
            set => this.RaiseAndSetIfChanged(ref _onTheEdge, value);
        }
        
        private bool _enableDebugStats = false;
        [DataMember]
        public bool EnableDebugStats
        {
            get => _enableDebugStats;
            set => this.RaiseAndSetIfChanged(ref _enableDebugStats, value);
        }

        private bool _useNativePowerPointImport = false;
        [DataMember]
        public bool UseNativePowerPointImport
        {
            get => _useNativePowerPointImport;
            set => this.RaiseAndSetIfChanged(ref _useNativePowerPointImport, value);
        }

        private bool _enableOutputNDI;
        [DataMember]
        public bool EnableOutputNDI
        {
            get => _enableOutputNDI;
            set => this.RaiseAndSetIfChanged(ref _enableOutputNDI, value);
        }

        private bool _enableLyricsOutputNDI;
        [DataMember]
        public bool EnableLyricsOutputNDI
        {
            get => _enableLyricsOutputNDI;
            set => this.RaiseAndSetIfChanged(ref _enableLyricsOutputNDI, value);
        }

        private bool _enableStageDisplayNDI;
        [DataMember]
        public bool EnableStageDisplayNDI
        {
            get => _enableStageDisplayNDI;
            set => this.RaiseAndSetIfChanged(ref _enableStageDisplayNDI, value);
        }

        private bool _onStartupShowOutput;
        [DataMember]
        public bool OnStartupShowOutput
        {
            get => _onStartupShowOutput;
            set => this.RaiseAndSetIfChanged(ref _onStartupShowOutput, value);
        }

        private bool _onStartupShowStage;
        [DataMember]
        public bool OnStartupShowStage
        {
            get => _onStartupShowStage;
            set => this.RaiseAndSetIfChanged(ref _onStartupShowStage, value);
        }

        private bool _onStartupShowLogo;
        [DataMember]
        public bool OnStartupShowLogo
        {
            get => _onStartupShowLogo;
            set => this.RaiseAndSetIfChanged(ref _onStartupShowLogo, value);
        }

        private DisplayModel? _stageDisplayBounds;
        [DataMember]
        public DisplayModel? StageDisplayBounds
        {
            get => _stageDisplayBounds;
            set => this.RaiseAndSetIfChanged(ref _stageDisplayBounds, value);
        }

        private DisplayModel? _outputDisplayBounds;
        [DataMember]
        public DisplayModel? OutputDisplayBounds
        {
            get => _outputDisplayBounds;
            set => this.RaiseAndSetIfChanged(ref _outputDisplayBounds, value);
        }

        private string _libraryPath = @"C:\VisionScreens\TestSongs\";
        [DataMember]
        public string LibraryPath
        {
            get => _libraryPath;
            set => this.RaiseAndSetIfChanged(ref _libraryPath, value);
        }

        private string? _mediaLibraryPath;
        [DataMember]
        public string? MediaLibraryPath
        {
            get => _mediaLibraryPath;
            set => this.RaiseAndSetIfChanged(ref _mediaLibraryPath, value);
        }

        private string? _motionBackgroundLibraryPath;
        [DataMember]
        public string? MotionBackgroundLibraryPath
        {
            get => _motionBackgroundLibraryPath;
            set => this.RaiseAndSetIfChanged(ref _motionBackgroundLibraryPath, value);
        }

        private string _slideThemesPath =Constants.SLIDE_THEMES_DIR;
        [DataMember]
        public string SlideThemesPath
        {
            get => _slideThemesPath;
            set => this.RaiseAndSetIfChanged(ref _slideThemesPath, value);
        }

        private Guid? _defaultSongThemeId;
        [DataMember]
        public Guid? DefaultSongThemeId
        {
            get => _defaultSongThemeId;
            set => this.RaiseAndSetIfChanged(ref _defaultSongThemeId, value);
        }

        private Guid? _defaultSongMotionThemeId;
        [DataMember]
        public Guid? DefaultSongMotionThemeId
        {
            get => _defaultSongMotionThemeId;
            set => this.RaiseAndSetIfChanged(ref _defaultSongMotionThemeId, value);
        }

        private Guid? _defaultScriptureThemeId;
        [DataMember]
        public Guid? DefaultScriptureThemeId
        {
            get => _defaultScriptureThemeId;
            set => this.RaiseAndSetIfChanged(ref _defaultScriptureThemeId, value);
        }

        private string _ndiMainOutputName = "VisionScreens Main Output";
        [DataMember]
        public string NdiMainOutputName
        {
            get => _ndiMainOutputName;
            set => this.RaiseAndSetIfChanged(ref _ndiMainOutputName, value);
        }
        
        private string _ndiLyricsOutputName = "VisionScreens Lower Thirds";

        [DataMember]
        public string NdiLyricsOutputName
        {
            get => _ndiLyricsOutputName;
            set => this.RaiseAndSetIfChanged(ref _ndiLyricsOutputName, value);
        }

        private string _googleClientId;

        [DataMember]
        public String GoogleClientId
        {
            get => _googleClientId;
            set => this.RaiseAndSetIfChanged(ref _googleClientId, value);
        }
        
        private string _googleClientSecret;

        [DataMember]
        public String GoogleClientSecret
        {
            get => _googleClientSecret;
            set => this.RaiseAndSetIfChanged(ref _googleClientSecret, value);
        }
        
        private String _logoGraphicFile = @"avares://HandsLiftedApp.Core/Assets/DefaultTheme/logo-default.png";
        [DataMember]
        public String LogoGraphicFile { get => _logoGraphicFile; set => this.RaiseAndSetIfChanged(ref _logoGraphicFile, value); }
        
        private ObservableAsPropertyHelper<Bitmap?> _logoBitmap;
        [IgnoreDataMember]
        public Bitmap? LogoBitmap => _logoBitmap.Value;

        private BaseSlideTheme _defaultTheme = new BaseSlideTheme();
        [DataMember]
        public BaseSlideTheme DefaultTheme
        {
            get => _defaultTheme; set => this.RaiseAndSetIfChanged(ref _defaultTheme, value);
        }
        
        // private List<BaseSlideTheme> _designs = new() { new BaseSlideTheme() };
        public List<BaseSlideTheme> Designs { get => new(){DefaultTheme}; }
        
        private double _slideThumbnailSizeMultiplier = 80;
        [DataMember]
        public double SlideThumbnailSizeMultiplier
        {
            get => _slideThumbnailSizeMultiplier;
            set => this.RaiseAndSetIfChanged(ref _slideThumbnailSizeMultiplier, value);
        }

        // Main Slides view: show song items as plain lyrics text instead of rendered slide thumbnails
        // (easier to read while operating a live service).
        private bool _slidesTextMode;
        [DataMember]
        public bool SlidesTextMode
        {
            get => _slidesTextMode;
            set => this.RaiseAndSetIfChanged(ref _slidesTextMode, value);
        }

        // Text mode: shrink (never grow) lyrics that would overflow the slide box; when off they end with an ellipsis.
        private bool _slidesTextAutoFit = true;
        [DataMember]
        public bool SlidesTextAutoFit
        {
            get => _slidesTextAutoFit;
            set => this.RaiseAndSetIfChanged(ref _slidesTextAutoFit, value);
        }

        // Text mode font size, in 1280x720 slide units (scales with the thumbnail size). 64 is about the largest size at
        // which a typical 4-line stanza keeps one lyric line per row; the slider (MainView) runs 24-120. Above ~80
        // shrink-to-fit lands on the same size for most stanzas - only short ones use the larger sizes.
        private double _slidesTextModeFontSize = 64;
        [DataMember]
        public double SlidesTextModeFontSize
        {
            get => _slidesTextModeFontSize;
            set => this.RaiseAndSetIfChanged(ref _slidesTextModeFontSize, value);
        }

        private double _songEditorThumbnailSizeMultiplier = 80;
        [DataMember]
        public double SongEditorThumbnailSizeMultiplier
        {
            get => _songEditorThumbnailSizeMultiplier;
            set => this.RaiseAndSetIfChanged(ref _songEditorThumbnailSizeMultiplier, value);
        }

        // Tile size of MediaLibraryQueryView (Home library + Motion Background picker); 100 = 200x120.
        // 80 (160x96) fits three columns in the Motion Background picker's 560px-wide browser.
        private double _mediaLibraryThumbnailSizeMultiplier = 80;
        [DataMember]
        public double MediaLibraryThumbnailSizeMultiplier
        {
            get => _mediaLibraryThumbnailSizeMultiplier;
            set => this.RaiseAndSetIfChanged(ref _mediaLibraryThumbnailSizeMultiplier, value);
        }

        // Slide thumbnail height in the slide block library's preview pane; 100 = 80 high.
        private double _slideBlockPreviewSizeMultiplier = 80;
        [DataMember]
        public double SlideBlockPreviewSizeMultiplier
        {
            get => _slideBlockPreviewSizeMultiplier;
            set => this.RaiseAndSetIfChanged(ref _slideBlockPreviewSizeMultiplier, value);
        }

        private double _mainNavPaneWidth = 260;
        [DataMember]
        public double MainNavPaneWidth
        {
            get => _mainNavPaneWidth;
            set => this.RaiseAndSetIfChanged(ref _mainNavPaneWidth, value);
        }

        private double _mainLivePaneWidth = 300;
        [DataMember]
        public double MainLivePaneWidth
        {
            get => _mainLivePaneWidth;
            set => this.RaiseAndSetIfChanged(ref _mainLivePaneWidth, value);
        }

        [DataContract]
        public class DisplayModel : ReactiveObject
        {
            public DisplayModel()
            {
            }

            public DisplayModel(PixelRect bounds)
            {
                X = bounds.X;
                Y = bounds.Y;
                Width = bounds.Width;
                Height = bounds.Height;
            }

            /// <summary>
            /// Gets the Label.
            /// </summary>
            [DataMember]
            public string Label { get; set; } = "Display";

            /// <summary>
            /// Gets the X position.
            /// </summary>
            [DataMember]
            public int X { get; set; }

            /// <summary>
            /// Gets the Y position.
            /// </summary>
            [DataMember]
            public int Y { get; set; }

            /// <summary>
            /// Gets the width.
            /// </summary>
            [DataMember]
            public int Width { get; set; }

            /// <summary>
            /// Gets the height.
            /// </summary>
            [DataMember]
            public int Height { get; set; }

            public override string? ToString()
            {
                return $"{Label} ({X}, {Y}) {Width} x {Height}";
            }

            public override bool Equals(object? obj)
            {
                if (obj is DisplayModel)
                {
                    DisplayModel dm = obj as DisplayModel;
                    return this.X == dm.X
                        && this.Y == dm.Y
                        && this.Width == dm.Width
                        && this.Height == dm.Height;
                }
                return base.Equals(obj);
            }

            public override int GetHashCode()
            {
                unchecked // Allow arithmetic overflow, numbers will just "wrap around"
                {
                    int hashcode = 1430287;
                    hashcode = hashcode * 7302013 ^ X.GetHashCode();
                    hashcode = hashcode * 7302013 ^ Y.GetHashCode();
                    hashcode = hashcode * 7302013 ^ Width.GetHashCode();
                    hashcode = hashcode * 7302013 ^ Height.GetHashCode();
                    return hashcode;
                }
            }
        }
    }
}
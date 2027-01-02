using System;
using System.IO;
using System.Reactive.Linq;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using LibMpv.Client;
using Newtonsoft.Json;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core
{
    public class Globals : ReactiveObject
    {
        private static readonly Lazy<Globals> _instance = new Lazy<Globals>(() => new Globals());
        public static Globals Instance => _instance.Value;

        private ObservableAsPropertyHelper<Bitmap?> _logoBitmap;
        public Bitmap? LogoBitmap => _logoBitmap.Value;

        // Private constructor to enforce singleton pattern
        private Globals()
        {
            // refactor with OnStartup?
        }

        public MainViewModel MainViewModel { get; set; }
        public MpvContext? MpvContextInstance { get; set; }

        public AppPreferencesViewModel AppPreferences { get; set; }

        /// <summary>
        /// Set to true by OnShutdown() so windows can distinguish an app-exit close
        /// (which must be allowed) from a user-triggered close (which may be suppressed).
        /// </summary>
        public bool IsShuttingDown { get; private set; }

        /// <summary>
        /// Debug-only, in-memory (not persisted) toggle controlling whether ProjectorWindow
        /// and StageDisplayWindow show a taskbar entry. Set from DebugWindow.
        /// </summary>
        private bool _showOutputWindowsInTaskbar;
        public bool ShowOutputWindowsInTaskbar
        {
            get => _showOutputWindowsInTaskbar;
            set => this.RaiseAndSetIfChanged(ref _showOutputWindowsInTaskbar, value);
        }

        public ImportWorkerThread ImportWorkerThread { get; } = new();
        public SlideRenderQueue SlideRenderQueue { get; } = new SlideRenderQueue();
        public HandsLiftedApp.Core.Models.Library.SongLibraryIndex SongLibraryIndex { get; } = new();
        public HandsLiftedApp.Core.Models.Library.SlideBlockIndex SlideBlockIndex { get; } = new();
        public HandsLiftedApp.Core.Models.Library.SlideThemeLibrary SlideThemeLibrary { get; } = new();
        public HandsLiftedApp.Core.Services.RemoteControl.RemoteControlServer? RemoteControlServer { get; private set; }

        public void OnStartup(IApplicationLifetime applicationLifetime)
        {
            if (Design.IsDesignMode)
            {
                return;
            }

            Directory.CreateDirectory(Constants.APP_DATA_DIR);

            // Init failures are collected in StartupIssues; App shows them to the user (see App.axaml.cs).
            NativeDependencyCheck.CheckCurrentInstall();

            // NDI starts lazily when the projector opens, so its failures arrive after startup.
            AvaloniaNDI.NDISendContainer.InitializationFailed += ReportNdiFailure;

            // initialize LibMPV before MainViewModel
            try
            {
                MpvContextInstance = new MpvContext();
                // MpvContextInstance.SetPropertyString("video-display", "no");
                MpvContextInstance.SetPropertyString("video-sync", "display-resample");
                MpvContextInstance.SetPropertyString("force-window", "no");
                MpvContextInstance.SetPropertyString("vo", "libmpv");
                // Per-channel level metadata for the LivePane video audio meter (see MpvAudioLevelSource).
                MpvContextInstance.SetPropertyString("af", HandsLiftedApp.Core.Audio.MpvAudioLevelSource.FilterSpec);

                Log.Information("LibMPV API {Version}", MpvContextInstance.GetMpvClientApiGetApiVersion());
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "LibMPV failed to initialize");
                // A missing file is already reported by the native-dependency check above; this covers
                // libmpv being present but failing to load (e.g. one of its own dependencies is missing).
                if (!StartupIssues.Has(StartupIssues.MissingFilesKey))
                    StartupIssues.Report("libmpv", "Video playback unavailable",
                        $"The video library (libmpv) failed to start: {ex.Message}\n" +
                        "Videos and motion backgrounds will not play.");
            }

            try
            {
                var x = LoadConfigFromResource("HandsLiftedApp.Core.SyncfusionLicenseKey");
                string syncfusionLicenseKey = new StreamReader(x).ReadToEnd().Trim();
                Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicenseKey);
                Log.Information("SyncfusionLicenseProvider initialized");
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "SyncfusionLicenseProvider failed to initialize");
                StartupIssues.Report("syncfusion", "Document import licence problem",
                    $"The component licence failed to register: {ex.Message}\n" +
                    "PDF and Office document features may show a licence banner or not work.");
            }

            // Initialize app preferences state here
            {
                if (File.Exists(Constants.APP_STATE_FILEPATH))
                {
                    var json = File.ReadAllText(Constants.APP_STATE_FILEPATH);
                    AppPreferences = JsonConvert.DeserializeObject<AppPreferencesViewModel>(json);
                }
                else
                {
                    AppPreferences = AppPreferencesViewModel.CreateNew(Constants.DATA_DIR_OVERRIDE);
                    if (Constants.DATA_DIR_OVERRIDE != null)
                        Directory.CreateDirectory(AppPreferences.MediaLibraryPath!);
                }
            }

            // custom fonts live in <media library>\Fonts; load before themes/slides render
            if (AppPreferences != null) CustomFontService.Start(AppPreferences);

            ReloadSlideThemes();

            ThumbnailEngineSettings.UseMpvEngine = true;
            StallDiagnostics.Start();

            AsyncImageLoader.ImageLoader.AsyncImageLoader = new ThumbnailImageLoader(
                ThumbnailEngineSettings.UseMpvEngine
                    ? new MpvThumbnailImageLoader()
                    : new WindowsThumbnailImageLoader());

            // Native PowerPoint import (Windows-only)
            if (OperatingSystem.IsWindows())
            {
                PowerPointImportSettings.UseNativeInterop = AppPreferences.UseNativePowerPointImport;
                try
                {
                    NativePowerPointImportService.Initialize(BuildConstants.HelperExeHash);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "NativePowerPointImportService failed to initialize");
                    StartupIssues.Report("powerpoint-helper", "PowerPoint import unavailable",
                        $"The PowerPoint import helper failed to start: {ex.Message}\n" +
                        "Importing PowerPoint files will not work.");
                }
                AppPreferences.WhenAnyValue(p => p.UseNativePowerPointImport)
                    .Subscribe(val => PowerPointImportSettings.UseNativeInterop = val);
            }

            MainViewModel = new();
            MainViewModel.Playlist.Designs = SlideThemeLibrary.Themes;
            SlidePreloadService.Initialize(MainViewModel.Playlist);
            // Resolve + decode the logo now (background thread) so the first slide change never waits on it.
            _ = HandsLiftedApp.Core.Render.Skia.Builders.SlideSpecResolver.ResolveLogoPathAsync(MainViewModel.Playlist);

            // tools\devtools.ps1 sets HANDSLIFTED_NO_REMOTE_CONTROL: the WebSocket listener on 127.0.0.1 raises a Windows
            // Firewall prompt on a fresh build, which blocks clicking through the app during a live check.
            if (Environment.GetEnvironmentVariable("HANDSLIFTED_NO_REMOTE_CONTROL") is { Length: > 0 })
            {
                Log.Information("Remote control server disabled by HANDSLIFTED_NO_REMOTE_CONTROL");
            }
            else
            {
                RemoteControlServer = new HandsLiftedApp.Core.Services.RemoteControl.RemoteControlServer();
                RemoteControlServer.Start();
            }

            // Create an observable that combines the changes to both LogoBitmap properties
            _logoBitmap = MainViewModel.WhenAnyValue(x => x.Playlist.LogoBitmap)
                .Merge(AppPreferences.WhenAnyValue(x => x.LogoBitmap))
                .Select(_ => MainViewModel.Playlist.LogoBitmap ?? AppPreferences.LogoBitmap)
                .ToProperty(this, x => x.LogoBitmap);
        }

        private static void ReportNdiFailure(string reason)
        {
            // A missing Processing.NDI.Lib is already covered by the native-dependency check.
            if (StartupIssues.Has(StartupIssues.MissingFilesKey)) return;
            StartupIssues.Report("ndi", "NDI output unavailable", reason + "\nNDI output will not work.");
        }

        public void OnShutdown()
        {
            IsShuttingDown = true;

            // Before the windows close and before mpv is disposed: the NDI outputs read its frames on threads of their
            // own, and a projector window that was never shown is not closed at all.
            MainViewModel?.ProjectorWindow?.DisposeNdiOutputs();

            try
            {
                RemoteControlServer?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error disposing RemoteControlServer");
            }

            // Any edit made within the last debounce window (500ms) has a save still pending on
            // a timer that may never fire once the process exits — flush it now.
            SongLibraryIndex.FlushPendingSaves();
            SlideBlockIndex.FlushPendingSaves();
            SlideThemeLibrary.FlushPendingSaves();

            NativePowerPointImportService.Shutdown();

            if (MpvContextInstance != null)
            {
                // MpvContext.Dispose() calls mpv_terminate_destroy() which can block for
                // hundreds of milliseconds waiting for libmpv's internal threads to exit.
                // Running it off the UI thread lets Avalonia's shutdown proceed without
                // hanging the dispatcher; Environment.Exit(0) in Program.cs kills any
                // remaining native threads if they don't finish in time.
                var ctx = MpvContextInstance;
                MpvContextInstance = null;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { ctx.Dispose(); }
                    catch (Exception ex) { Log.Error(ex, "Error disposing MpvContext"); }
                });
            }

            try
            {
                ImportWorkerThread?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error disposing ImportWorkerThread");
            }
        }

        public static string ResolveSlideThemesFolder(string? configured) =>
            string.IsNullOrWhiteSpace(configured) ? Constants.SLIDE_THEMES_DIR : configured;

        /// <summary>
        /// Persists app preferences immediately. Preferences are otherwise only written on app
        /// exit, which would lose a changed setting on a crash.
        /// </summary>
        public void SaveAppPreferences()
        {
            try
            {
                Directory.CreateDirectory(Constants.APP_DATA_DIR);
                File.WriteAllText(Constants.APP_STATE_FILEPATH, JsonConvert.SerializeObject(AppPreferences));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to save app preferences to {Path}", Constants.APP_STATE_FILEPATH);
            }
        }

        public void ReloadSlideThemes()
        {
            var folder = ResolveSlideThemesFolder(AppPreferences?.SlideThemesPath);
            SlideThemeLibrary.Initialize(folder, AppPreferences?.DefaultTheme);
        }

        private static Stream LoadConfigFromResource(string configFileName)
        {
            Assembly assembly;
            Stream configStream = null;
            try
            {
                assembly = Assembly.GetExecutingAssembly();
                configStream = (Stream)assembly.GetManifestResourceStream(configFileName);
            }
            catch (Exception ex)
            {
                Log.Error(ex.ToString());
            }

            return configStream;
        }
    }
}
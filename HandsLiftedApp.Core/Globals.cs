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
using ReactiveUI;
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

        /// <summary>
        /// Non-null when startup found a broken install (native DLLs missing from a publish, or libmpv
        /// failing to initialise). App.OnFrameworkInitializationCompleted shows it to the user once.
        /// </summary>
        public StartupWarning? StartupWarning { get; private set; }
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
        public HandsLiftedApp.Core.Models.Library.SlideThemeLibrary SlideThemeLibrary { get; } = new();

        private HandsLiftedApp.Core.PortalSync.PortalSyncService? _portalSync;

        /// <summary>The one portal service for the whole app (the Portal Sync window and the background pull share its sign-in and
        /// conflict list). Created on first use, on the UI thread.</summary>
        public HandsLiftedApp.Core.PortalSync.PortalSyncService PortalSync => _portalSync ??= new();

        /// <summary>The background pull; null until <see cref="OnStartup"/> has run (tests and tools never start it).</summary>
        public HandsLiftedApp.Core.PortalSync.PortalLiveSync? PortalLive { get; private set; }
        public HandsLiftedApp.Core.Services.RemoteControl.RemoteControlServer? RemoteControlServer { get; private set; }

        public void OnStartup(IApplicationLifetime applicationLifetime)
        {
            if (Design.IsDesignMode)
            {
                return;
            }

            Directory.CreateDirectory(Constants.APP_DATA_DIR);

            StartupWarning = NativeDependencyCheck.CheckCurrentInstall();

            // initialize LibMPV before MainViewModel
            try
            {
                MpvContextInstance = new MpvContext();
                // MpvContextInstance.SetPropertyString("video-display", "no");
                MpvContextInstance.SetPropertyString("video-sync", "display-resample");
                MpvContextInstance.SetPropertyString("force-window", "no");
                MpvContextInstance.SetPropertyString("vo", "libmpv");
 
                Log.Information("LibMPV API {Version}", MpvContextInstance.GetMpvClientApiGetApiVersion());
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "LibMPV failed to initialize");
                // A missing file is already reported by the native-dependency check above; this covers
                // libmpv being present but failing to load (e.g. one of its own dependencies is missing).
                StartupWarning ??= new StartupWarning(
                    "Video playback unavailable",
                    $"The video library (libmpv) failed to start: {ex.Message}\n\n" +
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
                    AppPreferences = new AppPreferencesViewModel();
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
                NativePowerPointImportService.Initialize(BuildConstants.HelperExeHash);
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

            // Background portal sync (off until the person ticks it in Portal Sync). Never while the projector or stage display is on.
            PortalLive = new HandsLiftedApp.Core.PortalSync.PortalLiveSync(
                PortalSync,
                enabled: () => PortalSync.State.AutoPull,
                isLive: () => MainViewModel.ProjectorWindow is { IsVisible: true } || MainViewModel.StageDisplayWindow is { IsVisible: true },
                notify: text => MessageBus.Current.SendMessage(new HandsLiftedApp.Core.Models.UI.ToastMessage { Text = text, DurationMs = 5000 }));
            PortalLive.Start();

            // Create an observable that combines the changes to both LogoBitmap properties
            _logoBitmap = MainViewModel.WhenAnyValue(x => x.Playlist.LogoBitmap)
                .Merge(AppPreferences.WhenAnyValue(x => x.LogoBitmap))
                .Select(_ => MainViewModel.Playlist.LogoBitmap ?? AppPreferences.LogoBitmap)
                .ToProperty(this, x => x.LogoBitmap);
        }

        public void OnShutdown()
        {
            IsShuttingDown = true;
            PortalLive?.Dispose();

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
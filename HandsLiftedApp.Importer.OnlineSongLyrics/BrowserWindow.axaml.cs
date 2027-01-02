using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using HandsLiftedApp.Importer.OnlineSongLyrics.Clipboard;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Importer.OnlineSongLyrics
{
    public partial class BrowserWindow : Window
    {
        public static string TEST_DATA = @"Before The Throne Of God

Verse 1
Before the throne of God above
I have a strong and perfect plea
A great High Priest whose name is Love
Who ever lives and pleads for me

Verse 2
My name is graven on His hands
My name is written on His heart
I know that while in heaven He stands
No tongue can bid me thence depart

Verse 3
When Satan tempts me to despair
And tells me of the guilt within
Upward I look and see Him there
Who made an end of all my sin

Verse 4
Because the sinless Saviour died
My sinful soul is counted free
For God the Just is satisfied
To look on Him and pardon me

Verse 5
Behold Him there the risen Lamb
My perfect spotless Righteousness
The great unchangeable I AM
The King of glory and of grace

Verse 6
One with Himself I cannot die
My soul is purchased by His blood
My life is hid with Christ on high
With Christ my Saviour and my God

Charitie Lees Bancroft
CCLI Song #990391
© Public Domain
For use solely with the SongSelect® Terms of Use.  All rights reserved. www.ccli.com
CCLI License #317371";

        public event EventHandler<string>? TextSelected;

        private WindowsHwndSource windowClipboardManager;
        private DispatcherTimer? _urlPollTimer;

        public BrowserWindow()
        {
            DataContext = new BrowserWindowViewModel();

            InitializeComponent();

            // Keep the WebView2 profile (cookies, i.e. the SongSelect login) in a fixed per-user
            // folder. By default WebView2 puts it next to the exe, so each new install folder
            // starts with an empty profile and the user is signed out. Must be hooked before the
            // native adapter is created.
            if (!Design.IsDesignMode && OperatingSystem.IsWindows())
            {
                PART_WebView.EnvironmentRequested += (sender, args) =>
                {
                    if (args is WindowsWebView2EnvironmentRequestedEventArgs webView2)
                    {
                        var userDataFolder = ImporterBrowserProfile.UserDataFolder;
                        Directory.CreateDirectory(userDataFolder);
                        webView2.UserDataFolder = userDataFolder;
                        webView2.ProfileName = "SongSelect";

                        var created = Directory.GetCreationTime(userDataFolder);
                        Console.WriteLine($"[SongSelect] WebView2 profile: {userDataFolder} (folder created {created:u})");
                    }
                };
            }
            // DataContext = new BrowserViewModel(PART_WebView);

            // PART_WebView.ShowDeveloperTools();

            if (Design.IsDesignMode)
            {
                return;
            }

            Opened += ((sender, args) =>
            {
                IntPtr handle = TryGetPlatformHandle().Handle;
                Debug.Print(handle.ToString());

                // Initialize the clipboard now that we have a window source to use
                // TODO: implement for other platforms
                if (OperatingSystem.IsWindows())
                {
                    windowClipboardManager = WindowsHwndSource.FromHwnd(handle);
                    windowClipboardManager.ClipboardChanged += ClipboardChanged;
                }

                PART_WebView.Source = new Uri("https://songselect.com");
            });

            Closing += ((sender, args) => { _urlPollTimer?.Stop(); });

            // Source only updates on full page loads, so poll to catch SPA/pushState navigation too.
            _urlPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

            // Reroutes any site copy button's clipboard write here (see ClipboardInterceptScript);
            // reinjected per navigation since a fresh document resets the JS context.
            PART_WebView.WebMessageReceived += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(args.Body) && DataContext is BrowserWindowViewModel vm)
                {
                    vm.SelectedClipboardData = args.Body;
                }
            };

            PART_WebView.NavigationCompleted += (sender, args) =>
            {
                UpdateCurrentUrl(args.Request);
                _urlPollTimer.Start();
                _ = PART_WebView.InvokeScript(ClipboardInterceptScript);

                // Sites often issue login cookies as session-only, so they vanish when this window (and its
                // WebView2 process) closes. Re-issue them with an expiry so the login survives
                // reopening the importer and restarting the app. Runs after every navigation so a
                // login, or a server-side cookie renewal, is picked up.
                _ = SessionCookiePersistence.PersistAsync(PART_WebView);
            };

            _urlPollTimer.Tick += async (sender, args) =>
            {
                try
                {
                    // InvokeScript returns results JSON-encoded, so decode rather than use the raw string.
                    var raw = await PART_WebView.InvokeScript("location.href");
                    var href = raw != null ? JsonSerializer.Deserialize<string>(raw) : null;
                    if (Uri.TryCreate(href, UriKind.Absolute, out var uri))
                    {
                        UpdateCurrentUrl(uri);
                    }
                }
                catch (InvalidOperationException)
                {
                    // Racing a fresh Navigate() call that hasn't loaded a page yet - next tick retries.
                }
            };
        }

        private void UpdateCurrentUrl(Uri? url)
        {
            if (url != null && DataContext is BrowserWindowViewModel vm)
            {
                vm.CurrentUrl = url.ToString();
            }
        }

        protected virtual void OnTextSelected(string selectedText)
        {
            TextSelected?.Invoke(this, selectedText);
        }

        private void ClipboardChanged(object sender, EventArgs e)
        {
            // Create a new task that represents the asynchronous operation
            Clipboard.TryGetTextAsync()
                .ContinueWith(t =>
                {
                    string result = t.Result;

                    string TEST_DATA = @"Before The Throne Of God

Verse 1
Before the throne of God above
I have a strong and perfect plea
A great High Priest whose name is Love
Who ever lives and pleads for me";

                    // todo: validation
                    // string must have:
                    // - song title (... or not)
                    // - stanza > at least 1

                    // if (result.Split('\n').Length > 1)

                    Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        // AddClipboardFormatListener fires an initial WM_CLIPBOARDUPDATE as soon as it's
                        // registered (on window Opened), which would otherwise leak whatever was already
                        // sitting in the clipboard before the user ever clicked "Let's start!".
                        if (DataContext is BrowserWindowViewModel { HasStarted: true } vm)
                        {
                            vm.SelectedClipboardData = result;
                        }
                    });
                    Console.WriteLine($"The final result is: {result}");
                });
        }

        private void BackButton_OnClick(object? sender, RoutedEventArgs e)
        {
            PART_WebView.GoBack();
        }

        private void ForwardButton_OnClick(object? sender, RoutedEventArgs e)
        {
            PART_WebView.GoForward();
        }

        private void ReloadButton_OnClick(object? sender, RoutedEventArgs e)
        {
            PART_WebView.Refresh();
        }

        private const string ClipboardInterceptScript = @"
            (function(){
                if (!navigator.clipboard || !window.chrome || !window.chrome.webview) return;
                navigator.clipboard.writeText = function(text) {
                    window.chrome.webview.postMessage(text);
                    return Promise.resolve();
                };
            })()";

        private const string TriggerCopyLyricsScript = @"
            (function(){
                var wrapper = document.querySelector('[data-user-activity=""Copied Lyrics""]');
                var btn = wrapper ? wrapper.querySelector('button') : null;
                if (!btn) btn = document.getElementById('lyricsCopyButton');
                if (btn) { btn.click(); return true; }
                return false;
            })()";

        private async void CopyLyricsButton_OnClick(object? sender, RoutedEventArgs e)
        {
            // Triggers site's own copy button: data-user-activity hook on the summary page,
            // or #lyricsCopyButton toolbar button on the full lyrics/chords/lead/vocal sheet view.
            await PART_WebView.InvokeScript(TriggerCopyLyricsScript);
        }

        private void Button_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is BrowserWindowViewModel vm)
            {
                vm.HasStarted = true;
            }

            Carousel.SelectedIndex = 1;
        }

        // Debug methods
        private void WarningButton_OnClick(object? sender, RoutedEventArgs e)
        {
            Clipboard.SetTextAsync(TEST_DATA);
        }

        private void WarningButton2_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is BrowserWindowViewModel vm)
            {
                vm.SelectedClipboardData = string.Empty;
            }

            Carousel.SelectedIndex = 0;
        }

        private void ImportSongButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is BrowserWindowViewModel vm)
            {
                if (!string.IsNullOrEmpty(vm.SelectedClipboardData))
                {
                    OnTextSelected(vm.SelectedClipboardData);
                }
            }

            Close();
        }
    }
}
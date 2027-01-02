using Avalonia;
using Avalonia.Headless;
using HandsLiftedApp.Core;
using ReactiveUI.Avalonia.Reactive;

namespace HandsLiftedApp.UiTests;

/// <summary>Avalonia app configuration for headless runs: the real <see cref="App"/> (so styles/themes match), real Skia rendering, no display.</summary>
public static class HeadlessEntry
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseReactiveUI(_ => { })
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

[TestClass]
public static class HeadlessSession
{
    public static string DataDir { get; private set; } = "";
    private static HeadlessUnitTestSession? _session;
    private static Timer? _memoryGuard;

    /// <summary>
    /// Memory builds up over a run (tools\test.ps1 runs the classes in batches to stay well under this). A runaway
    /// testhost must not exhaust the machine.
    /// </summary>
    private const long MemoryLimitBytes = 3L * 1024 * 1024 * 1024;

    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        _memoryGuard = new Timer(_ =>
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            if (process.PrivateMemorySize64 > MemoryLimitBytes)
                Environment.FailFast($"UI tests used over {MemoryLimitBytes >> 30} GB of memory: stopping testhost");
        }, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250));

        // Redirect all app state away from the user's real %APPDATA%\HandsLifted. Must happen before
        // HandsLiftedApp.Core.Constants is first touched.
        DataDir = Path.Combine(Path.GetTempPath(), "HandsLiftedUiTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DataDir);
        Environment.SetEnvironmentVariable("HANDSLIFTED_DATA_DIR", DataDir);

        // One application and dispatcher for the whole run. The default (per test) resets Dispatcher.UIThread
        // between tests, and whichever thread touches it next becomes the UI thread: app work still running on a
        // background thread then takes it, and the following test fails with "a different thread owns it".
        _session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEntry), AvaloniaTestIsolationLevel.PerAssembly);
    }

    [AssemblyCleanup]
    public static async Task Cleanup()
    {
        // MSTest runs this straight after the last test, possibly inline on the session's own thread (the
        // continuation of its last Dispatch). Dispose waits for that thread to finish, so get off it first.
        await Task.Yield();
        _session?.Dispose();
        _memoryGuard?.Dispose();
        try { Directory.Delete(DataDir, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>Runs <paramref name="body"/> on the headless UI thread and returns when it completes.</summary>
    public static Task Run(Action body) => _session!.Dispatch(body, CancellationToken.None);

    public static Task<T> Run<T>(Func<T> body) => _session!.Dispatch(body, CancellationToken.None);

    /// <summary>Same as <see cref="RunAsync"/>: an async body is pumped to completion and its exceptions fail the test.</summary>
    public static Task Run(Func<Task> body) => RunAsync(body);

    /// <summary>
    /// Runs an async <paramref name="body"/> on the headless UI thread, pumping its dispatcher (timers, continuations)
    /// until the body finishes, and surfaces its exceptions. HeadlessUnitTestSession has no Dispatch(Func&lt;Task&gt;)
    /// overload: a plain <c>Dispatch(body, ...)</c> with a <c>Func&lt;Task&gt;</c> binds to Dispatch&lt;Task&gt;(Func&lt;T&gt;),
    /// which returns after the body's first await without observing it (its assertions can never fail the test, and
    /// timers never fire). That is why the body is wrapped to return a non-Task value here.
    /// </summary>
    public static Task RunAsync(Func<Task> body) =>
        _session!.Dispatch<object?>(async () => { await body(); return null; }, CancellationToken.None);
}

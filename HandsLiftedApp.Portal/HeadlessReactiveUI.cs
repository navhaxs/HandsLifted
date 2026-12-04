using System.Reactive.Concurrency;
using ReactiveUI;
using ReactiveUI.Builder;

namespace HandsLiftedApp.Portal;

/// <summary>
/// The Data models are <c>ReactiveObject</c>s. Outside the desktop app (the web/WASM host, tests) there is no UI framework to
/// initialise ReactiveUI, and the default schedulers start threads (the browser has none). Call once at start-up; safe to repeat.
/// </summary>
public static class HeadlessReactiveUI
{
    private static bool _done;

    public static void Init()
    {
        if (_done) return;
        RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
        RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
        RxSchedulers.TaskpoolScheduler = ImmediateScheduler.Instance;
        _done = true;
    }
}

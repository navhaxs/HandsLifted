using System;
using System.Reactive.Linq;

namespace HandsLiftedApp.Core.Utils;

public static class SwitchLatestObservable
{
    /// <summary>
    /// System.Reactive's <c>Switch</c> under a name of its own: ReactiveUI's generator namespace declares a
    /// <c>Switch</c> extension too, so the bare call is ambiguous.
    /// </summary>
    public static IObservable<T> SwitchLatest<T>(this IObservable<IObservable<T>> sources) =>
        Observable.Switch(sources);
}

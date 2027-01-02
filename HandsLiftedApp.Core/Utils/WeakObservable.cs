using System;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace HandsLiftedApp.Core.Utils;

public static class WeakObservable
{
    /// <summary>
    /// Subscribes to <paramref name="source"/> without letting it keep the subscriber alive. Use it for anything
    /// that outlives its subscriber (a theme, the playlist, a song item as seen by its slides).
    /// <para>
    /// The subscriber must hold the returned subscription (directly, or through a chain rooted in its own
    /// properties): nothing else does, so a dropped one stops receiving after the next garbage collection.
    /// Once the subscriber is gone, the source lets go at its next notification.
    /// </para>
    /// </summary>
    public static IObservable<T> Weakly<T>(this IObservable<T> source) =>
        Observable.Create<T>(observer =>
        {
            var relay = new Relay<T>(observer);
            relay.Upstream.Disposable = source.Subscribe(relay);
            return new Hold<T>(observer, relay.Upstream);
        });

    /// <summary>What the source holds: only a weak path to the subscriber.</summary>
    private sealed class Relay<T>(IObserver<T> observer) : IObserver<T>
    {
        private readonly WeakReference<IObserver<T>> _observer = new(observer);

        public SingleAssignmentDisposable Upstream { get; } = new();

        public void OnNext(T value)
        {
            if (_observer.TryGetTarget(out var target)) target.OnNext(value);
            else Upstream.Dispose();
        }

        public void OnError(Exception error)
        {
            if (_observer.TryGetTarget(out var target)) target.OnError(error);
        }

        public void OnCompleted()
        {
            if (_observer.TryGetTarget(out var target)) target.OnCompleted();
        }
    }

    /// <summary>What the subscriber holds: keeps its own observer alive for as long as it is.</summary>
    private sealed class Hold<T>(IObserver<T> observer, IDisposable upstream) : IDisposable
    {
        private IObserver<T>? _observer = observer;

        public void Dispose()
        {
            _observer = null;
            upstream.Dispose();
        }
    }
}

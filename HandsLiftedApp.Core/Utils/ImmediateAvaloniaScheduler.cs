using System;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using Avalonia.Threading;

namespace HandsLiftedApp.Core.Utils;

/// <summary>
/// The main-thread scheduler: work scheduled from the UI thread runs at once, work from other threads is posted.
/// <para>
/// This is how ReactiveUI.Avalonia's scheduler behaved up to 12.0. The one that replaced it always posts, and the
/// app depends on running inline: a slide moved or replaced must be live before the next statement runs, or the
/// projector shows a blank or another slide in between.
/// </para>
/// </summary>
public sealed class ImmediateAvaloniaScheduler : LocalScheduler
{
    public static readonly ImmediateAvaloniaScheduler Instance = new();

    // work that schedules more work is posted past this depth, so a feedback loop cannot overflow the stack
    private const int MaxReentrantSchedules = 32;
    private int _depth;

    private ImmediateAvaloniaScheduler()
    {
    }

    public override IDisposable Schedule<TState>(TState state, TimeSpan dueTime,
        Func<IScheduler, TState, IDisposable> action)
    {
        var due = Scheduler.Normalize(dueTime);

        // _depth is only touched on the UI thread
        if (due == TimeSpan.Zero && Dispatcher.UIThread.CheckAccess() && _depth < MaxReentrantSchedules)
        {
            _depth++;
            try
            {
                return action(this, state);
            }
            finally
            {
                _depth--;
            }
        }

        var scheduled = new SingleAssignmentDisposable();
        var pending = new BooleanDisposable();

        void Run()
        {
            if (!pending.IsDisposed) scheduled.Disposable = action(this, state);
        }

        if (due == TimeSpan.Zero)
        {
            Dispatcher.UIThread.Post(Run, DispatcherPriority.Background);
            return new CompositeDisposable(pending, scheduled);
        }

        return new CompositeDisposable(pending, DispatcherTimer.RunOnce(Run, due), scheduled);
    }
}

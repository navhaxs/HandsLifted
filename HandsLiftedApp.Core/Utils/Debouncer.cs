using System;
using System.Threading;
using Serilog;

namespace HandsLiftedApp.Core.Utils;

/// <summary>
/// Runs the latest action, on a thread-pool thread, once calls have stopped for the delay. Unlike DebounceThrottle's
/// DebounceDispatcher, which silently drops a call made while its previous action is still running, every call is
/// followed by a run: an edit made during a save or re-render is picked up afterwards. Runs never overlap.
/// </summary>
public sealed class Debouncer
{
    private readonly object _gate = new();
    private readonly object _running = new();
    private readonly TimeSpan _delay;
    private readonly Timer _timer;
    private Action? _pending;

    public Debouncer(int delayMs)
    {
        _delay = TimeSpan.FromMilliseconds(delayMs);
        _timer = new Timer(_ => RunPending(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Debounce(Action action)
    {
        lock (_gate)
        {
            _pending = action;
            _timer.Change(_delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void RunPending()
    {
        lock (_running)
        {
            Action? action;
            lock (_gate)
            {
                action = _pending;
                _pending = null;
            }

            try
            {
                action?.Invoke();
            }
            catch (Exception ex)
            {
                // On a timer thread: an escaping exception would end the process.
                Log.Error(ex, "Debounced action failed");
            }
        }
    }
}


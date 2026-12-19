using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Serilog;

namespace HandsLiftedApp.Core.Utils
{
    /// <summary>
    /// Opt-in stall diagnostics (set HANDSLIFTED_DIAG=1). Samples UI-thread dispatch latency and
    /// ThreadPool pressure every 250 ms and logs a warning when either looks starved, plus a
    /// heartbeat line while thumbnail loads are in flight. Used to find out whether slow slide
    /// navigation while browsing a big network folder is UI-thread blocking or ThreadPool starvation.
    /// </summary>
    public static class StallDiagnostics
    {
        public static bool Enabled { get; } =
            Environment.GetEnvironmentVariable("HANDSLIFTED_DIAG") is { Length: > 0 };

        private static int _thumbsInFlight;
        private static int _thumbsWaiting;
        private static int _started;

        public static int ThumbsInFlight => Volatile.Read(ref _thumbsInFlight);
        public static int ThumbsWaiting => Volatile.Read(ref _thumbsWaiting);

        public static void ThumbWaiting(int delta) => Interlocked.Add(ref _thumbsWaiting, delta);
        public static void ThumbInFlight(int delta) => Interlocked.Add(ref _thumbsInFlight, delta);

        public static void Start()
        {
            if (!Enabled || Interlocked.Exchange(ref _started, 1) == 1) return;

            Log.Information("[Diag] Stall diagnostics enabled (HANDSLIFTED_DIAG)");
            _ = Task.Factory.StartNew(Loop, TaskCreationOptions.LongRunning);
        }

        private static async Task Loop()
        {
            var beats = 0;
            var lastGcPause = GC.GetTotalPauseDuration();
            var lastGen2 = GC.CollectionCount(2);
            while (true)
            {
                var sw = Stopwatch.StartNew();
                var tcs = new TaskCompletionSource();
                Dispatcher.UIThread.Post(() => tcs.TrySetResult(), DispatcherPriority.Input);
                await tcs.Task.ConfigureAwait(false);
                var uiLagMs = sw.ElapsedMilliseconds;

                // How long a fresh ThreadPool work item waits before it starts running.
                sw.Restart();
                var poolTcs = new TaskCompletionSource();
                ThreadPool.QueueUserWorkItem(_ => poolTcs.TrySetResult());
                await poolTcs.Task.ConfigureAwait(false);
                var poolLagMs = sw.ElapsedMilliseconds;

                var pending = ThreadPool.PendingWorkItemCount;
                ThreadPool.GetMaxThreads(out var maxWorkers, out _);
                ThreadPool.GetAvailableThreads(out var freeWorkers, out _);
                var busyWorkers = maxWorkers - freeWorkers;

                var gcPause = GC.GetTotalPauseDuration();
                var gcPauseMs = (long)(gcPause - lastGcPause).TotalMilliseconds;
                lastGcPause = gcPause;
                var gen2 = GC.CollectionCount(2);
                var gen2Delta = gen2 - lastGen2;
                lastGen2 = gen2;
                var heapMb = GC.GetTotalMemory(false) / (1024 * 1024);

                var starved = uiLagMs > 150 || poolLagMs > 150 || pending > 10;
                if (starved)
                {
                    Log.Warning(
                        "[Diag] STALL uiLag={UiLag}ms poolLag={PoolLag}ms poolPending={Pending} poolBusy={Busy} poolThreads={Threads} thumbsInFlight={InFlight} thumbsWaiting={Waiting} gcPause={GcPause}ms gen2={Gen2} heap={Heap}MB",
                        uiLagMs, poolLagMs, pending, busyWorkers, ThreadPool.ThreadCount, ThumbsInFlight, ThumbsWaiting,
                        gcPauseMs, gen2Delta, heapMb);
                }
                else if (ThumbsInFlight + ThumbsWaiting > 0 && ++beats % 8 == 0)
                {
                    Log.Debug(
                        "[Diag] ok uiLag={UiLag}ms poolLag={PoolLag}ms poolPending={Pending} poolBusy={Busy} thumbsInFlight={InFlight} thumbsWaiting={Waiting}",
                        uiLagMs, poolLagMs, pending, busyWorkers, ThumbsInFlight, ThumbsWaiting);
                }

                await Task.Delay(250).ConfigureAwait(false);
            }
        }
    }
}

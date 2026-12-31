using Avalonia.Threading;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class HeadlessSessionTests
{
    /// <summary>
    /// The app leaves background work behind (thumbnail renders, watchers, output threads) that posts to
    /// <see cref="Dispatcher.UIThread"/> whenever it likes, including between two tests. That must not move the UI
    /// thread away from the headless session.
    /// </summary>
    [TestMethod]
    public async Task BackgroundPostBetweenTests_LeavesTheUiThreadWithTheSession()
    {
        // Set the session up first: nothing of the app's is running before that.
        await HeadlessSession.Run(() => { });

        using var stop = new CancellationTokenSource();
        var poster = new Thread(() =>
        {
            // Reading the property is what claims the dispatcher. Don't post from a loop like this: the session's
            // dispatcher lives for the whole run, so every queued job would be kept (gigabytes within a second).
            while (!stop.IsCancellationRequested)
                _ = Dispatcher.UIThread;
        });
        poster.Start();
        try
        {
            for (var i = 0; i < 20; i++)
                await HeadlessSession.Run(() => Dispatcher.UIThread.VerifyAccess());
        }
        finally
        {
            stop.Cancel();
            poster.Join();
        }
    }
}

using System;
using System.Threading;
using HandsLiftedApp.Core.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests;

[TestClass]
public class DebouncerTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

    [TestMethod]
    public void CallMadeWhileTheActionRuns_RunsAfterIt()
    {
        var debouncer = new Debouncer(20);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var second = new ManualResetEventSlim();
        var firstFinished = false;
        var overlapped = false;

        debouncer.Debounce(() =>
        {
            started.Set();
            release.Wait(Generous);
            firstFinished = true;
        });
        Assert.IsTrue(started.Wait(Generous), "the first action never started");

        debouncer.Debounce(() =>
        {
            overlapped = !firstFinished;
            second.Set();
        });
        Assert.IsFalse(second.Wait(200), "the second action ran alongside the first");
        release.Set();

        Assert.IsTrue(second.Wait(Generous), "the second call was dropped");
        Assert.IsFalse(overlapped);
    }
}

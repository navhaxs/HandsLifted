using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Core.PortalSync;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests;

[TestClass]
public class PortalLiveSyncTests
{
    private sealed class FakeSource : ILivePullSource
    {
        public bool SignedIn { get; set; } = true;
        public bool CanResume { get; set; }
        public List<PortalConflict> Conflicts { get; } = new();
        IReadOnlyList<PortalConflict> ILivePullSource.Conflicts => Conflicts;
        public int Pulls { get; private set; }
        public int Resumes { get; private set; }
        public PullReport? Result { get; set; } = Report();
        public Action? DuringFetch { get; set; }
        public Exception? Throw { get; set; }

        public Task<bool> TryResumeAsync(CancellationToken ct = default)
        {
            Resumes++;
            if (CanResume) SignedIn = true;
            return Task.FromResult(CanResume);
        }

        public Task<PullReport?> PullWhileAsync(Func<bool> proceed, CancellationToken ct = default)
        {
            Pulls++;
            if (Throw != null) throw Throw;
            DuringFetch?.Invoke();
            return Task.FromResult(proceed() ? Result : null);
        }
    }

    private static PullReport Report() => new(0, 0, 0, 0, Array.Empty<string>(), Array.Empty<PlanRecord>());

    private static PortalConflict Conflict(Guid id) => new(PushKind.Song, id, "Mine", "Theirs",
        new RecordEnvelope("songs", new RecordMeta(id, 2, DateTimeOffset.UnixEpoch), JsonDocument.Parse("{}").RootElement.Clone()));

    private readonly List<string> _toasts = new();
    private bool _enabled = true;
    private bool _live;

    private PortalLiveSync Live(FakeSource source) => new(source, () => _enabled, () => _live, _toasts.Add);

    [TestMethod]
    public async Task Nothing_happens_while_the_setting_is_off()
    {
        _enabled = false;
        var source = new FakeSource();

        Assert.IsFalse(await Live(source).TickAsync());

        Assert.AreEqual(0, source.Pulls);
        Assert.AreEqual(0, source.Resumes);
    }

    [TestMethod]
    public async Task Nothing_is_fetched_while_the_projector_is_on()
    {
        _live = true;
        var source = new FakeSource();
        var live = Live(source);

        Assert.IsFalse(await live.TickAsync());

        Assert.AreEqual(0, source.Pulls);
        StringAssert.Contains(live.Status, "projector");
    }

    [TestMethod]
    public async Task Changes_fetched_just_as_the_projector_comes_on_are_not_applied()
    {
        var source = new FakeSource { Result = Report() with { SongsUpdated = 3 }, DuringFetch = () => _live = true };
        var live = Live(source);

        Assert.IsFalse(await live.TickAsync());

        Assert.AreEqual(1, source.Pulls, "fetched, then held back at the moment of applying");
        Assert.AreEqual(0, _toasts.Count);
        StringAssert.Contains(live.Status, "projector");
    }

    [TestMethod]
    public async Task Not_signed_in_and_unable_to_resume_means_no_pull()
    {
        var source = new FakeSource { SignedIn = false, CanResume = false };
        var live = Live(source);

        Assert.IsFalse(await live.TickAsync());

        Assert.AreEqual(1, source.Resumes);
        Assert.AreEqual(0, source.Pulls);
        StringAssert.Contains(live.Status, "Not signed in");
    }

    [TestMethod]
    public async Task A_saved_sign_in_is_resumed_and_then_pulled()
    {
        var source = new FakeSource { SignedIn = false, CanResume = true };

        Assert.IsTrue(await Live(source).TickAsync());

        Assert.AreEqual(1, source.Pulls);
    }

    [TestMethod]
    public async Task A_pull_that_changed_things_says_so_and_a_quiet_one_does_not()
    {
        var source = new FakeSource { Result = Report() with { SongsUpdated = 2, ThemesAdded = 1 } };
        var live = Live(source);

        Assert.IsTrue(await live.TickAsync());
        Assert.AreEqual("Portal: 2 songs and 1 theme updated", _toasts.Single());

        source.Result = Report();
        Assert.IsTrue(await live.TickAsync());
        Assert.AreEqual(1, _toasts.Count, "nothing changed, nothing to interrupt anyone for");
        StringAssert.Contains(live.Status, "Checked the portal");
    }

    [TestMethod]
    public async Task Only_conflicts_not_already_waiting_are_announced()
    {
        var waiting = Guid.NewGuid();
        var fresh = Guid.NewGuid();
        var source = new FakeSource { Result = Report() with { Conflicts = new[] { Conflict(waiting), Conflict(fresh) } } };
        source.Conflicts.Add(Conflict(waiting));

        await Live(source).TickAsync();

        StringAssert.Contains(_toasts.Single(), "1 needs your decision");
    }

    [TestMethod]
    public async Task A_conflict_already_waiting_alone_is_not_announced_again()
    {
        var waiting = Guid.NewGuid();
        var source = new FakeSource { Result = Report() with { Conflicts = new[] { Conflict(waiting) } } };
        source.Conflicts.Add(Conflict(waiting));

        await Live(source).TickAsync();

        Assert.AreEqual(0, _toasts.Count);
    }

    [TestMethod]
    public async Task Being_offline_is_quiet_and_the_next_tick_tries_again()
    {
        var source = new FakeSource { Throw = new PortalException("no route to host") };
        var live = Live(source);

        Assert.IsFalse(await live.TickAsync());
        StringAssert.Contains(live.Status, "Could not reach the portal");
        Assert.AreEqual(0, _toasts.Count);

        source.Throw = null;
        Assert.IsTrue(await live.TickAsync());
    }

    [TestMethod]
    public void The_service_keeps_one_conflict_list_and_tells_listeners_when_it_changes()
    {
        var service = new PortalSyncService(Path.Combine(Path.GetTempPath(), "portal-live-" + Guid.NewGuid().ToString("N") + ".json"));
        var changes = 0;
        service.Changed += () => changes++;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        service.SetConflicts(new[] { Conflict(a) });
        service.MergeConflicts(new[] { Conflict(b) });
        service.RemoveConflict(a);

        CollectionAssert.AreEqual(new[] { b }, service.Conflicts.Select(c => c.Id).ToArray());
        Assert.AreEqual(3, changes);
    }

    [TestMethod]
    public void Merging_conflicts_replaces_the_older_entry_for_the_same_record()
    {
        var service = new PortalSyncService(Path.Combine(Path.GetTempPath(), "portal-live-" + Guid.NewGuid().ToString("N") + ".json"));
        var id = Guid.NewGuid();
        service.SetConflicts(new[] { Conflict(id) });

        service.MergeConflicts(new[] { Conflict(id) with { ServerName = "Newer" } });

        Assert.AreEqual("Newer", service.Conflicts.Single().ServerName);
    }

    [TestMethod]
    public void Automatic_pulling_is_off_by_default_and_remembered()
    {
        var path = Path.Combine(Path.GetTempPath(), "portal-live-" + Guid.NewGuid().ToString("N") + ".json");
        var service = new PortalSyncService(path);
        Assert.IsFalse(service.State.AutoPull);

        service.SetAutoPull(true);

        Assert.IsTrue(new PortalSyncService(path).State.AutoPull);
        File.Delete(path);
    }
}

using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class MonsterDiscoverySchedulerTest
{
    private sealed class World
    {
        public readonly Dictionary<nint, MHWildsMonsterBasicData> Tracked = new();
        public readonly List<string> Events = new();
        public readonly MonsterDiscoveryBatch<MHWildsMonsterBasicData> Batch;

        public World()
        {
            Batch = new(Tracked, static data => data, address =>
            {
                Events.Add($"remove {Tracked[address].Id}");
                Tracked.Remove(address);
            }, (address, data) =>
            {
                Tracked.Add(address, data);
                Events.Add($"add {data.Id}");
            });
        }

        public void Read(nint[]? addresses, int? id)
        {
            Batch.Begin(addresses);
            if (addresses is [var address] && Batch.NeedsIdentity(address) && id.HasValue)
                Batch.Observe(address, new() { Id = id.Value, IsEnabled = 1 });
        }
    }

    [TestMethod]
    public void UnknownListDoesNotRecreateTrackedMonstersButValidEmptyListRemovesThem()
    {
        var world = new World();
        world.Read([10], 1);
        world.Batch.Publish();
        world.Read(null, null);
        world.Batch.Publish();
        world.Read([10], 1);
        world.Batch.Publish();
        CollectionAssert.AreEqual(new[] { "add 1" }, world.Events);
        world.Read([], null);
        world.Batch.Publish();
        CollectionAssert.AreEqual(new[] { "add 1", "remove 1" }, world.Events);
    }

    [TestMethod]
    public void DiscardedRemovalThenAddressReuseReplacesMonsterOnlyOnPoll()
    {
        var clock = new Clock();
        var world = new World();
        world.Read([10], 1);
        world.Batch.Publish();
        int pass = 0;
        using var scheduler = new MonsterDiscoveryScheduler(() =>
        {
            switch (++pass)
            {
                case 1: world.Read([], null); break;
                case 2: world.Batch.BeginStage(); world.Read(null, null); break;
                case 3: world.Read([10], null); break;
                default: world.Read([10], 2); break;
            }
            return Task.CompletedTask;
        }, world.Batch.Publish, clock);

        scheduler.Poll();
        clock.Tick();
        scheduler.Invalidate();
        scheduler.Poll();
        for (int i = 0; i < 2; i++)
        {
            clock.Tick();
            scheduler.Poll();
            Assert.AreEqual(1, world.Tracked[10].Id);
            Assert.IsTrue(world.Batch.NeedsIdentity(10));
        }
        clock.Tick();
        Assert.AreEqual(1, world.Tracked[10].Id);
        scheduler.Poll();
        Assert.AreEqual(2, world.Tracked[10].Id);
        clock.Tick();
        scheduler.Poll();
        CollectionAssert.AreEqual(new[] { "add 1", "remove 1", "add 2" }, world.Events);
    }

    [TestMethod]
    public void StageChangePreservesSameIdentityAndRefreshesChangedVariant()
    {
        var world = new World();
        world.Read([10], 1);
        world.Batch.Publish();
        world.Batch.BeginStage();
        world.Read([10], 1);
        world.Batch.Publish();
        world.Batch.Begin([10]);
        Assert.IsFalse(world.Batch.NeedsIdentity(10));
        Assert.AreEqual(1, world.Events.Count);
        world.Batch.BeginStage();
        world.Batch.Begin([10]);
        world.Batch.Observe(10, new() { Id = 1, IsEnabled = 1, LegendaryId = 2 });
        world.Batch.Publish();
        Assert.AreEqual(2, world.Tracked[10].LegendaryId);
        CollectionAssert.AreEqual(new[] { "add 1", "remove 1", "add 1" }, world.Events);
    }

    private sealed class Clock : TimeProvider, ITimer
    {
        private TimerCallback? _tick;
        public bool Stopped { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.IsNull(_tick);
            Assert.AreEqual(TimeSpan.Zero, dueTime);
            Assert.AreEqual(TimeSpan.FromMilliseconds(100), period);
            _tick = callback;
            return this;
        }

        // Permit even a late callback queued before Dispose.
        public void Tick() => _tick!(null);
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Stopped = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    [TestMethod]
    public void DiscoveryRunsOnlyOnTimerAndPublishesOnceOnPoll()
    {
        var clock = new Clock();
        int reads = 0, applied = 0;
        using var scheduler = new MonsterDiscoveryScheduler(
            () => { reads++; return Task.CompletedTask; }, () => applied++, clock);
        for (int i = 0; i < 100; i++)
            scheduler.Poll();
        Assert.AreEqual(0, reads);
        clock.Tick();
        clock.Tick();
        Assert.AreEqual(1, reads);
        Assert.AreEqual(0, applied);
        scheduler.Poll();
        scheduler.Poll();
        Assert.AreEqual(1, applied);
        clock.Tick();
        scheduler.Poll();
        Assert.AreEqual(2, applied);
    }

    [TestMethod, Timeout(5000)]
    public void SlowDiscoveryDoesNotBlockCombatOrQueueCatchUpWork()
    {
        var clock = new Clock();
        var slow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, applied = 0;
        using var scheduler = new MonsterDiscoveryScheduler(
            () => { reads++; return slow.Task; }, () => applied++, clock);
        scheduler.Poll();
        clock.Tick();
        for (int i = 0; i < 20; i++)
        {
            scheduler.Poll();
            clock.Tick();
        }
        Assert.AreEqual(1, reads);
        Assert.AreEqual(0, applied);
        slow.SetResult();
        Assert.IsTrue(SpinWait.SpinUntil(() => { scheduler.Poll(); return applied == 1; }, 2000));
        Assert.AreEqual(1, reads);
    }

    [TestMethod]
    public void StageChangeDropsCompletedAndInFlightResults()
    {
        var clock = new Clock();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, applied = 0;
        using var scheduler = new MonsterDiscoveryScheduler(
            () => ++reads == 2 ? pending.Task : Task.CompletedTask, () => applied++, clock);
        scheduler.Poll();
        clock.Tick();
        scheduler.Invalidate();
        scheduler.Poll();
        Assert.AreEqual(0, applied);
        clock.Tick();
        scheduler.Invalidate();
        Assert.IsTrue(scheduler.ShouldStop);
        pending.SetResult();
        Assert.IsTrue(SpinWait.SpinUntil(() => { clock.Tick(); return reads == 3; }, 2000));
        scheduler.Poll();
        Assert.AreEqual(1, applied);
    }

    [TestMethod]
    public void FailureDoesNotPublishPartialResultsAndNextTickRetries()
    {
        var clock = new Clock();
        int reads = 0, applied = 0;
        using var scheduler = new MonsterDiscoveryScheduler(
            () => ++reads == 1 ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask,
            () => applied++, clock);
        scheduler.Poll();
        clock.Tick();
        scheduler.Poll();
        Assert.AreEqual(0, applied);
        clock.Tick();
        scheduler.Poll();
        Assert.AreEqual(1, applied);
    }

    [TestMethod]
    public void DetachStopsTimerAndIgnoresQueuedTicksAndResults()
    {
        var clock = new Clock();
        int reads = 0, applied = 0;
        using var scheduler = new MonsterDiscoveryScheduler(
            () => { reads++; return Task.CompletedTask; }, () => applied++, clock);
        scheduler.Poll();
        clock.Tick();
        scheduler.Dispose();
        clock.Tick();
        scheduler.Poll();
        Assert.IsTrue(clock.Stopped);
        Assert.IsTrue(scheduler.ShouldStop);
        Assert.AreEqual(1, reads);
        Assert.AreEqual(0, applied);
    }
}

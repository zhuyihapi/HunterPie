using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class MonsterDiscoverySchedulerTest
{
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

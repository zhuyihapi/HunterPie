using HunterPie.TestSupport;
using HunterPie.Core.Domain;
using HunterPie.Core.Scan.Service;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class ScanPassTests
{
    private sealed class Source(IScanService service, Func<Task> poll) : Scannable(null!, service)
    {
        public IScanService Registration => ScanService;

        [ScannableMethod]
        private Task Read() => poll();
    }

    [DataTestMethod, Timeout(10000)]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task RetiredChildrenCannotJoinNextAttachment(bool afterRestart, bool fixedRate)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        using var again = new CancellationTokenSource();
        int stale = 0, live = 0, marker = 0;
        using var service = new ScanLoop(_ =>
        {
            if (Volatile.Read(ref marker) != 0)
                completed.TrySetResult();
        }, () => 10);
        Task LatePoll()
        {
            Interlocked.Increment(ref stale);
            return Task.CompletedTask;
        }
        using var old = new Source(service, async () =>
        {
            entered.TrySetResult();
            await release.Task;
            _ = new Source(service, LatePoll);
            registered.TrySetResult();
        });
        service.Start(stop.Token, fixedRate);
        await entered.Task;
        await stop.CancelAsync();
        using var fresh = new Source(service, () =>
        {
            Interlocked.Increment(ref live);
            restarted.TrySetResult();
            return Task.CompletedTask;
        });
        if (afterRestart)
        {
            service.Start(again.Token, fixedRate);
            await restarted.Task;
        }
        // Also test the inherited service outside the old execution context.
        using var child = new Source(old.Registration, LatePoll);
        release.SetResult();
        await registered.Task;
        // Wait for a full pass whose snapshot must include any leaked children.
        using var sentinel = new Source(service, () =>
        {
            Volatile.Write(ref marker, 1);
            return Task.CompletedTask;
        });
        if (!afterRestart)
            service.Start(again.Token, fixedRate);
        await completed.Task;
        await again.CancelAsync();
        Assert.IsTrue(live > 0);
        Assert.AreEqual(0, stale);
    }

    [TestMethod]
    public void RegistrationChangesApplyOnlyToTheNextPass()
    {
        var pass = new ScanPass();
        var service = new ManualService();
        int old = 0, next = 0;
        using var departing = new Source(service, () => { old++; return Task.CompletedTask; });
        using var added = new Source(service, () => { next++; return Task.CompletedTask; });
        using var first = new Source(service, () =>
        {
            pass.Remove(departing);
            pass.Add(added);
            return Task.CompletedTask;
        });
        pass.Add(first);
        pass.Add(departing);
        pass.Run(default, 1);
        Assert.AreEqual((1, 0), (old, next));
        pass.Run(default, 1);
        Assert.AreEqual((1, 1), (old, next));
    }

    [TestMethod, Timeout(5000)]
    public async Task DrainJoinsAnInterruptedScanBeforeContextDisposal()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        using var service = new ScanLoop(_ => { });
        using var source = new Source(service, () =>
        {
            entered.TrySetResult();
            return release.Task;
        });

        service.Start(stop.Token);
        await entered.Task;
        await stop.CancelAsync();
        Task drain = service.DrainAsync();
        Assert.IsFalse(drain.IsCompleted);
        release.SetResult();
        await drain;
    }

    [TestMethod, Timeout(5000)]
    public async Task CancellationInterruptsBlockedWaveAndReconnectUsesFreshRoster()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        using var again = new CancellationTokenSource();
        using var service = new ScanLoop(_ => { });
        int calls = 0;
        using var old = new Source(service, () =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            return gate.Task;
        });
        try
        {
            service.Start(stop.Token);
            await started.Task;
            await stop.CancelAsync();
            using var fresh = new Source(service, () => { resumed.TrySetResult(); return Task.CompletedTask; });
            service.Start(again.Token);
            await resumed.Task;
            await again.CancelAsync();
            Assert.AreEqual(1, calls);
        }
        finally
        {
            gate.SetResult();
        }
    }

    [TestMethod, Timeout(5000)]
    public async Task BoundedWaveStopsBeforeStartingAnotherOnCancellation()
    {
        var pass = new ScanPass();
        var service = new ManualService();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        int calls = 0;
        for (int i = 0; i < 9; i++)
            pass.Add(new Source(service, () =>
            {
                if (++calls == 2)
                    started.SetResult();
                return gate.Task;
            }));
        Task run = Task.Run(() => pass.Run(stop.Token, 2), stop.Token);
        await started.Task;
        stop.Cancel();
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(async () => await run);
        gate.SetResult();
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public void OverrunsSkipMissedDeadlinesAndLegacyKeepsFullDelay()
    {
        TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);
        Assert.AreEqual(Ms(50), ScanPass.Delay(Ms(50), Ms(10), false));
        Assert.AreEqual(Ms(40), ScanPass.Delay(Ms(50), Ms(10), true));
        Assert.AreEqual(Ms(50), ScanPass.Delay(Ms(50), Ms(100), true));
        Assert.AreEqual(Ms(25), ScanPass.Delay(Ms(50), Ms(175), true));
    }

    [TestMethod]
    public void DecimatingTransientDataMissesHealthTimerAndEquipmentChanges()
    {
        (int hp, int timer, int gear, int damage)[] route =
            [(100, 0, 1, 0), (80, 1, 2, 12), (100, 0, 1, 12), (100, 0, 1, 12), (100, 0, 1, 12)];
        var frequent = new List<(int, int, int)>();
        var reduced = new List<(int, int, int)>();
        int sum = 0;
        for (int i = 0; i < route.Length; i++)
        {
            var sample = route[i];
            frequent.Add((sample.hp, sample.timer, sample.gear));
            if (i % 2 == 0)
                reduced.Add(frequent[^1]);
            sum += sample.damage - (i == 0 ? 0 : route[i - 1].damage);
        }
        Assert.IsTrue(frequent.Contains((80, 1, 2)));
        Assert.IsFalse(reduced.Contains((80, 1, 2)));
        Assert.AreEqual(12, sum);
    }
}

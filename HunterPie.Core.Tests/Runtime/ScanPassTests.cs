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
        [ScannableMethod]
        private Task Read() => poll();
    }

    [TestMethod]
    public void RegistrationChangesApplyOnlyToTheNextPass()
    {
        var pass = new ScanPass();
        var service = new ScanLifecycleTests.ManualService();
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
        var service = new ScanLifecycleTests.ManualService();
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

using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using System.Threading;
using HunterPie.Core.Architecture;
using HunterPie.Core.Domain;
using HunterPie.Core.Scan.Service;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class DiscoveryScanTests
{
    private sealed class FakeService : IScanService
    {
        public Observable<long> ElapsedTime { get; } = 0;
        public void Add(Scannable scannable) { }
        public void Remove(Scannable scannable) { }
    }

    private sealed class LiveUpdates(MonsterDiscoveryScheduler scheduler) : Scannable(null!, new FakeService())
    {
        public int Updates { get; private set; }

        [ScannableMethod]
        private Task PollDiscovery()
        {
            scheduler.Poll();
            return Task.CompletedTask;
        }

        [ScannableMethod]
        private Task RefreshHealth()
        {
            Updates++;
            return Task.CompletedTask;
        }

        public static Task MeasureDiscovery(AsyncDelegate read) =>
            RunMeasuredAsync(read, "MHWildsGame.GetMonstersAsync");
    }

    [TestMethod, Timeout(5000)]
    public async Task RealTimeScansFinishWhileDiscoveryIsPending()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var measured = new TaskCompletionSource<ScanMeasurement>(TaskCreationOptions.RunContinuationsAsynchronously);
        int applied = 0;
        Task Discover()
        {
            started.TrySetResult();
            return release.Task;
        }
        void Observe(ScanMeasurement sample)
        {
            if (sample.Name == "MHWildsGame.GetMonstersAsync")
                measured.TrySetResult(sample);
        }

        using var timer = new MonsterDiscoveryScheduler(
            () => LiveUpdates.MeasureDiscovery(Discover), () => applied++, TimeProvider.System);
        using var source = new LiveUpdates(timer);
        Scannable.Measured += Observe;
        try
        {
            await source.ScanAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            for (int pass = 0; pass < 20; pass++)
                await source.ScanAsync();
            Assert.AreEqual(21, source.Updates);
            Assert.AreEqual(0, applied);
            release.SetResult();
            var sample = await measured.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.IsTrue(sample.Pending);
            Assert.IsFalse(sample.Failed);
            Assert.IsTrue(SpinWait.SpinUntil(() => { timer.Poll(); return applied == 1; }, 1000));
        }
        finally
        {
            release.TrySetResult();
            Scannable.Measured -= Observe;
        }
    }
}

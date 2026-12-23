using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using System.Threading;
using HunterPie.Core.Architecture;
using HunterPie.Core.Domain;
using HunterPie.Core.Scan.Service;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class ScanMeasurementsTest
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

    private sealed class Demo() : Scannable(null!, new FakeService())
    {
        public int Completed;
        public TaskCompletionSource Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);

        [ScannableMethod]
        private Task Failure() => throw new InvalidOperationException("expected test failure");

        [ScannableMethod]
        private Task AsyncWork() => Pending.Task;

        [ScannableMethod]
        private Task SyncWork()
        {
            GC.KeepAlive(new byte[4096]);
            Completed++;
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task BrokenObserverCannotDisableScanners()
    {
        using var source = new Demo();
        source.Pending.SetResult();
        static void Broken(ScanMeasurement _) => throw new InvalidOperationException();
        Scannable.Measured += Broken;
        try
        {
            for (int i = 0; i < 5; i++)
                await source.ScanAsync();
            Assert.AreEqual(5, source.Completed);
        }
        finally
        {
            Scannable.Measured -= Broken;
        }
    }

    [TestMethod]
    public async Task ReportsAsyncAndSyncWorkAndKeepsScanningAfterThirdFailure()
    {
        using var source = new Demo();
        var samples = new List<ScanMeasurement>();
        Scannable.Measured += samples.Add;
        try
        {
            Scannable.MeasureAllocations = true;
            var first = source.ScanAsync();
            Assert.IsFalse(first.IsCompleted);
            source.Pending.SetResult();
            await first;
            Assert.IsTrue(samples.Exists(s => s.Name == "Demo.AsyncWork" && s.Pending));
            Assert.IsTrue(samples.Exists(s => s.Name == "Demo.SyncWork" && s.SynchronousBytes >= 4096));
            Scannable.MeasureAllocations = false;
            await source.ScanAsync();
            Assert.IsTrue(samples.Exists(s => s.Name == "Demo.SyncWork" && s.SynchronousBytes is null));
            await source.ScanAsync();
            await source.ScanAsync();
            Assert.AreEqual(3, samples.FindAll(s => s.Failed).Count);
            Assert.AreEqual(4, source.Completed);
        }
        finally
        {
            Scannable.MeasureAllocations = false;
            Scannable.Measured -= samples.Add;
        }
        int before = samples.Count;
        await source.ScanAsync();
        Assert.AreEqual(before, samples.Count);
        Assert.AreEqual(5, source.Completed);
    }
}

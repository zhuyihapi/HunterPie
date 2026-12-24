using HunterPie.Core.Architecture;
using HunterPie.Core.Domain;
using HunterPie.Core.Scan.Service;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class ScanLifecycleTests
{
    internal sealed class ManualService : IScanService
    {
        public Observable<long> ElapsedTime { get; } = 0;
        public HashSet<Scannable> Active { get; } = new();
        public void Add(Scannable scanner) => Active.Add(scanner);
        public void Remove(Scannable scanner) => Active.Remove(scanner);
    }

    private sealed record Reading(int Health);

    // The synthetic scan never reads process memory.
    private sealed class Source(ManualService service) : Scannable(null!, service)
    {
        public int Health { get; set; }
        public int Attempts { get; private set; }
        public bool Fail { get; set; }

        [ScannableMethod(typeof(Reading))]
        private Task ReadHealth() => Next(new Reading(Health));

        [ScannableMethod]
        private Task ReadOptionalData()
        {
            Attempts++;
            return Fail ? Task.FromException(new InvalidOperationException("Unavailable data")) : Task.CompletedTask;
        }
    }

    [TestMethod]
    public void DisposalOnlyRemovesTheDepartingSource()
    {
        var service = new ManualService();
        using var remaining = new Source(service);
        using (var departing = new Source(service))
            Assert.IsTrue(service.Active.Contains(departing));

        Assert.IsTrue(service.Active.SetEquals(new[] { remaining }));
    }

    [TestMethod]
    public async Task MiddlewareReceivesLiveDataUntilDetached()
    {
        using var source = new Source(new ManualService());
        var readings = new List<int>();
        async Task Record(Reading reading)
        {
            await Task.Yield();
            readings.Add(reading.Health);
        }

        source.MiddlewareFor<Reading>(Record);
        source.Health = 120;
        await source.ScanAsync();
        source.Health = 75;
        await source.ScanAsync();
        source.RemoveMiddleware<Reading>(Record);
        source.Health = 0;
        await source.ScanAsync();

        CollectionAssert.AreEqual(new[] { 120, 75 }, readings);
    }

    [TestMethod]
    public async Task PersistentFailureIsIsolatedWhileHealthyScansContinue()
    {
        using var source = new Source(new ManualService()) { Fail = true };
        int updates = 0;
        source.MiddlewareFor<Reading>(_ =>
        {
            updates++;
            return Task.CompletedTask;
        });

        // Leave room for the retry policy to evolve without freezing its exact threshold.
        const int scans = 20;
        for (int i = 0; i < scans; i++)
            await source.ScanAsync();

        Assert.IsTrue(source.Attempts > 1 && source.Attempts < scans);
        Assert.AreEqual(scans, updates);
    }
}

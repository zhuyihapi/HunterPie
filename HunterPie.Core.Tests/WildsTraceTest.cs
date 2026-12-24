using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using HunterPie.Integrations.Datasources.Common.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HunterPie.Core.Tests.Runtime;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;

namespace HunterPie.Core.Tests;

[TestClass]
[DoNotParallelize]
public class WildsTraceTest
{
    [TestMethod]
    public void BatchRejectionAndRevalidationKeepIdentityWithinOneStageOnly()
    {
        var trace = new WildsTrace(TimeProvider.System);
        var stage = new WildsStage(8);
        var tracked = new Dictionary<nint, MHWildsMonsterBasicData>();
        var batch = new MonsterDiscoveryBatch<MHWildsMonsterBasicData>(tracked, data => data,
            address => tracked.Remove(address),
            (address, data) =>
            {
                tracked.Add(address, data);
                trace.Publish(new(stage, data.Id), address, false);
            },
            (data, address) => trace.Publish(new(stage, data.Id), address, true));
        nint[] entries = [12345];
        var candidate = new MHWildsMonsterBasicData { Id = 42 };
        void Poll()
        {
            trace.Snapshot(stage, entries, WildsReason.PayloadUnavailable);
            batch.Begin(entries, stage);
            batch.Observe(entries[0], candidate);
            batch.Publish();
        }

        trace.Start();
        try
        {
            Poll();
            candidate.IsEnabled = 1;
            candidate.Category = 2;
            Poll();
            Assert.AreEqual(0, tracked.Count);
            candidate.Category = 0;
            Poll();
            Assert.AreEqual(1, tracked.Count);
            stage = new WildsStage(8);
            batch.BeginStage();
            Poll();
            Assert.AreEqual(1, tracked.Count);
            var events = trace.Take()!.Where(row => row.Entity != 0).ToArray();
            CollectionAssert.AreEqual(new[] { WildsReason.Disabled, WildsReason.WrongCategory,
                WildsReason.Accepted, WildsReason.Published, WildsReason.Accepted, WildsReason.Retained },
                events.Select(row => row.Reason).ToArray());
            Assert.IsTrue(events.Take(4).All(row => row.Entity == events[0].Entity && row.MonsterId == 42));
            Assert.AreNotEqual(events[0].Epoch, events[^1].Epoch);
            Assert.AreNotEqual(events[0].Entity, events[^1].Entity);
            Assert.AreEqual(events[^2].Entity, events[^1].Entity);
        }
        finally
        {
            trace.Stop();
        }
    }

    [TestMethod]
    public void DelayedHealthRecordsFirstValidReading()
    {
        var trace = new WildsTrace(TimeProvider.System);
        var stage = new WildsStage(9);
        var delayed = new WildsEntity(stage, 42);
        trace.Publish(delayed, 5, false);
        trace.Health(delayed, -1, 0);
        trace.Health(delayed, float.NaN, 100);
        var waiting = trace.Take()!;
        Assert.AreEqual(WildsReason.Published, waiting[^2].Reason);
        Assert.AreEqual(WildsReason.AwaitingHealth, waiting[^1].Reason);
        trace.Health(delayed, 75, 100);
        trace.Health(delayed, 74, 100);
        Assert.AreEqual(WildsReason.ValidHealth, trace.Take()!.Single().Reason);
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(10)]
    public async Task TraceMatchesActualInitializationAndSpawnDispatch(int action)
    {
        await ProductionMappers.EnsureInitializedAsync();
        using var monster = new MHWildsMonster(null!, new ScanLifecycleTests.ManualService(), 12345,
            new() { Id = 7, IsEnabled = 1 }, null!, new MonsterNameTests.Catalog(), new());
        var trace = new WildsTrace(TimeProvider.System);
        int spawns = 0, deaths = 0, captures = 0;
        monster.OnSpawn += (_, _) => spawns++;
        monster.OnDeath += (_, _) => deaths++;
        monster.OnCapture += (_, _) => captures++;
        trace.Start();
        try
        {
            monster.BindTrace(new WildsStage(9), 12345, false);
            monster.ApplyAction(action);
            Assert.AreEqual(action is 0 or 10, MonsterLifetime.For(monster).IsTerminal);
            await monster.FinishInitialization();
            await monster.FinishInitialization();
            Assert.AreEqual(action == 1 ? 1 : 0, spawns);
            Assert.AreEqual(action == 0 ? 1 : 0, deaths);
            Assert.AreEqual(action == 10 ? 1 : 0, captures);
            var reasons = trace.Take()!.Select(row => row.Reason).ToArray();
            Assert.AreEqual(WildsReason.Published, reasons[1]);
            if (action != 1)
                Assert.AreEqual(action == 10 ? WildsReason.CaptureBeforeInit : WildsReason.DeathBeforeInit, reasons[2]);
            Assert.AreEqual(WildsReason.Initialized, reasons[^2]);
            Assert.AreEqual(action == 1 ? WildsReason.SpawnSent : WildsReason.SuppressedTerminal, reasons[^1]);
        }
        finally
        {
            trace.Stop();
        }
    }

    [TestMethod]
    public void FloodReservesCapacityForTransitionsAndAccountsForLoss()
    {
        var trace = new WildsTrace(TimeProvider.System);
        var stage = new WildsStage(3);
        var entity = new WildsEntity(stage, 42);
        const int observations = 20000;
        for (int i = 0; i < observations; i++)
            trace.Candidate(stage, 55, i % 2 == 0 ? WildsReason.Disabled : WildsReason.WrongCategory);
        trace.Terminal(entity, false, true);
        var rows = trace.Take()!;
        Assert.IsTrue(rows.Count <= WildsTrace.Capacity + 1);
        Assert.AreEqual(WildsReason.Death, rows[^2].Reason);
        Assert.AreEqual(WildsStep.Loss, rows[^1].Step);
        Assert.AreEqual((long)observations, rows.Where(r => r.Step is WildsStep.Candidate or WildsStep.Loss).Sum(r => r.Count));
        Assert.IsNull(trace.Take());
    }
}

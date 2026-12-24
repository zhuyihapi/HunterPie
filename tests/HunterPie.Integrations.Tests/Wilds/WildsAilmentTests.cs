using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class WildsAilmentTests
{
    private static MHWildsAilment Active(float elapsed) => new()
    {
        IsActive = 1,
        Timer = new() { Current = elapsed, Max = 30 }
    };

    [TestMethod]
    public void RepeatedScansCountActivationsRatherThanFrames()
    {
        using var poison = new MHWildsMonsterAilment(new() { String = "AILMENT_POISON" });
        var counts = new List<int>();
        poison.OnCounterUpdate += (_, effect) => counts.Add(effect.Counter);

        poison.Update(Active(5));
        poison.Update(Active(5));
        poison.Update(Active(12));
        Assert.AreEqual(18f, poison.Timer);

        poison.Update(new MHWildsAilment { IsActive = 0, Timer = new() { Max = 30 } });
        Assert.AreEqual(0f, poison.Timer);

        poison.Update(Active(0));
        Assert.AreEqual(30f, poison.Timer);
        CollectionAssert.AreEqual(new[] { 1, 2 }, counts);
    }

    [TestMethod]
    public void FailingSubscriberDoesNotBlockOtherWidgetsAndDetachedWidgetStopsUpdating()
    {
        using var poison = new MHWildsMonsterAilment(new() { String = "AILMENT_POISON" });
        poison.OnTimerUpdate += (_, _) => throw new InvalidOperationException("Simulated widget failure");
        float displayed = 0;
        void Display(object? sender, IMonsterAilment effect) => displayed = effect.Timer;
        poison.OnTimerUpdate += Display;

        poison.Update(Active(3));
        Assert.AreEqual(27f, displayed);

        poison.OnTimerUpdate -= Display;
        poison.Update(Active(8));
        Assert.AreEqual(22f, poison.Timer);
        Assert.AreEqual(27f, displayed);
    }

    [TestMethod]
    public void UnchangedBuildupDoesNotRefreshTheWidgetOrTriggerAnActivation()
    {
        using var poison = new MHWildsMonsterAilment(new() { String = "AILMENT_POISON" });
        var readings = new List<float>();
        poison.OnBuildUpUpdate += (_, effect) => readings.Add(effect.BuildUp);
        var sample = new MHWildsBuildUp { Current = 45, Max = 100 };

        poison.Update(sample);
        poison.Update(sample);
        poison.Update(new MHWildsBuildUp { Current = 0, Max = 100 });

        CollectionAssert.AreEqual(new[] { 45f, 0f }, readings);
        Assert.AreEqual(0, poison.Counter);
    }
}

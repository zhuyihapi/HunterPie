using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Observability.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class LogReplayTests
{
    private sealed class Recorder(Action? onInfo = null) : ILogWriter
    {
        public List<string> Entries { get; } = new();
        public void Info(string message)
        {
            onInfo?.Invoke();
            Entries.Add(message);
        }

        public void Debug(string message) => Entries.Add(message);
        public void Warning(string message) => Entries.Add(message);
        public void Error(string message) => Entries.Add(message);
        public void Native(string message) => Entries.Add(message);
        public void Benchmark(string message) => Entries.Add(message);
    }

    [TestMethod]
    public void OverflowKeepsStartupAndTailWithoutFilteringLiveOversizedMessages()
    {
        LogLevel level = LogLevel.Info;
        LogDispatcher state = new(() => level);
        TaggeableLogger log = new(state, "t");
        Recorder live = new();
        state.Add(live);
        const int count = 20000;
        for (int i = 0; i < count; i++)
        {
            log.Info(i.ToString());
            log.Debug("filtered");
        }

        string limit = new('a', LogDispatcher.MaxLength - 4);
        log.Info(limit);
        for (int i = 0; i < 1000; i++)
            log.Info(limit + "x");

        level = LogLevel.Debug;
        Recorder late = new();
        state.Add(late);
        log.Info("live");
        int tail = LogDispatcher.RecentCapacity - 1;
        string[] expected = Enumerable.Range(0, LogDispatcher.StartupCapacity)
            .Concat(Enumerable.Range(count - tail, tail))
            .Select(i => $"[t] {i}")
            .Append("[t] " + limit).Append("[t] live").ToArray();
        CollectionAssert.AreEqual(expected, late.Entries);
        Assert.AreEqual(count + 1002, live.Entries.Count);
        Assert.AreEqual("[t] " + limit + "x", live.Entries[^2]);
        Assert.AreEqual("[t] live", live.Entries[^1]);
    }

    [TestMethod]
    public void RegistrationUsesCurrentThresholdWithoutRestoringFilteredDebug()
    {
        LogLevel? level = null;
        LogDispatcher state = new(() => level);
        TaggeableLogger log = new(state, "t");
        log.Debug("hidden");
        log.Info("startup");
        level = LogLevel.Warn;
        Recorder console = new();
        state.Add(console);
        log.Info("filtered");
        log.Warning("warn");
        level = LogLevel.Debug;
        Recorder file = new();
        state.Add(file);
        log.Debug("local");
        CollectionAssert.AreEqual(new[] { "[t] warn", "[t] local" }, console.Entries);
        CollectionAssert.AreEqual(new[] { "[t] startup", "[t] warn", "[t] local" }, file.Entries);
    }

    [TestMethod]
    public void EarlyWriterReceivesLiveStartupErrorsBeforeConfiguration()
    {
        LogLevel? level = null;
        LogDispatcher state = new(() => level);
        TaggeableLogger log = new(state, "t");
        Recorder file = new();
        state.Add(file);
        log.Debug("hidden");
        log.Error("migration");
        string oversized = new('x', LogDispatcher.MaxLength);
        log.Info(oversized);

        level = LogLevel.Info;
        log.Info("ready");
        Recorder console = new();
        state.Add(console);
        log.Warning("live");

        CollectionAssert.AreEqual(new[] { "[t] migration", "[t] " + oversized, "[t] ready", "[t] live" }, file.Entries);
        CollectionAssert.AreEqual(new[] { "[t] migration", "[t] ready", "[t] live" }, console.Entries);
    }

    [TestMethod]
    public async Task ConcurrentRegistrationHandsOffOnceInOrder()
    {
        LogDispatcher state = new(() => LogLevel.Info);
        TaggeableLogger log = new(state, "t");
        Recorder live = new();
        state.Add(live);
        for (int i = 0; i < 300; i++)
            log.Info(i.ToString());

        using ManualResetEventSlim replaying = new();
        using ManualResetEventSlim publishing = new();
        TimeSpan timeout = TimeSpan.FromSeconds(10);
        Recorder late = new(() =>
        {
            replaying.Set();
            Assert.IsTrue(publishing.Wait(timeout));
        });
        Task registration = Task.Run(() => state.Add(late));
        Task producer = Task.Run(() =>
        {
            Assert.IsTrue(replaying.Wait(timeout));
            publishing.Set();
            for (int i = 300; i < 1000; i++)
                log.Info(i.ToString());
        });
        await Task.WhenAll(registration, producer).WaitAsync(timeout);
        string[] expected = Enumerable.Range(0, 1000).Select(i => $"[t] {i}").ToArray();
        CollectionAssert.AreEqual(expected, live.Entries);
        CollectionAssert.AreEqual(expected, late.Entries);
    }
}

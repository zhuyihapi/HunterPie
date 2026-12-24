using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Process;
using HunterPie.Core.Domain.Process.Service;
using HunterPie.Core.Game.Events;
using HunterPie.Platforms.Windows.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Platforms.Tests;

[TestClass]
public class WatcherLifetimeTests
{
    private sealed class Strategy : IProcessAttachStrategy
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public string Name => "unused";
        public GameProcessType Game => GameProcessType.None;
        public ProcessStatus Status => ProcessStatus.Waiting;
        public event EventHandler<SimpleValueChangeEventArgs<ProcessStatus>> StatusChange { add { } remove { } }
        public bool CanAttach(Process process) => throw new NotSupportedException();

        public void SetStatus(ProcessStatus status)
        {
            Interlocked.Increment(ref Calls);
            Entered.TrySetResult();
            Release.Task.GetAwaiter().GetResult();
        }
    }

    [TestMethod, Timeout(5000)]
    public async Task StopJoinsInFlightWatcherAndCannotRestart()
    {
        var strategy = new Strategy();
        var watcher = new WindowsProcessWatcher([strategy]);
        watcher.Start(() => Task.CompletedTask);
        watcher.Start(() => Task.CompletedTask);
        await strategy.Entered.Task;
        Task stopping = watcher.DisposeAsync().AsTask();
        try
        {
            Assert.IsFalse(stopping.IsCompleted);
        }
        finally
        {
            strategy.Release.SetResult();
        }
        await stopping;
        watcher.Start(() => Task.CompletedTask);
        await watcher.DisposeAsync();
        Assert.AreEqual(1, strategy.Calls);
    }
}

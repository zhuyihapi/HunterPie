using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Memory;
using HunterPie.Core.Domain.Process;
using HunterPie.Core.Domain.Process.Service;
using HunterPie.Core.Game.Events;
using HunterPie.Platforms.Windows.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Platforms.Tests;

[TestClass]
public class WatcherLifetimeTests
{
    private sealed class Strategy(string name = "unused") : IProcessAttachStrategy
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public string Name => name;
        public GameProcessType Game => GameProcessType.None;
        public ProcessStatus Status { get; private set; }
        public event EventHandler<SimpleValueChangeEventArgs<ProcessStatus>> StatusChange { add { } remove { } }
        public bool CanAttach(Process process) => throw new NotSupportedException();

        public void SetStatus(ProcessStatus status)
        {
            Status = status;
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

    private sealed class Game : IWatchedProcess
    {
        public Func<bool> Query = () => false;
        public readonly TaskCompletionSource Updated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Disposals;
        public bool HasExited => Query();
        public string Name => "game";
        public GameProcessType Type => GameProcessType.MonsterHunterWilds;
        public Process SystemProcess => throw new NotSupportedException();
        public IMemoryAsync Memory => throw new NotSupportedException();
        public event EventHandler<EventArgs>? Focus { add { } remove { } }
        public event EventHandler<EventArgs>? Blur { add { } remove { } }

        public Task UpdateAsync()
        {
            Updated.TrySetResult();
            return Task.CompletedTask;
        }

        public void Dispose() => Disposals++;
    }

    [DataTestMethod, Timeout(10000)]
    [DataRow(true)]
    [DataRow(false)]
    public async Task QueryFailurePreservesOwnershipUntilRealExit(bool failDiscovery)
    {
        var strategy = new Strategy();
        strategy.Release.SetResult();
        var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int queries = 0, attempts = 0, starts = 0, exits = 0;
        var first = new Game
        {
            Query = () => !failDiscovery && ++queries == 1
                ? throw new InvalidOperationException("transient exit query")
                : exit.Task.IsCompleted
        };
        var next = new Game();
        var watcher = new WindowsProcessWatcher([strategy])
        {
            Discover = _ =>
            {
                if (++attempts == 1 && failDiscovery)
                    throw new Win32Exception(299, "transient discovery");
                return starts == 0 ? first : next;
            }
        };
        watcher.ProcessStart += (_, _) => starts++;
        watcher.ProcessExit += (_, _) => exits++;
        watcher.Start(() =>
        {
            draining.TrySetResult();
            return drained.Task;
        });

        try
        {
            await first.Updated.Task;
            Assert.AreSame(first, watcher.CurrentProcess);
            Assert.AreEqual(ProcessStatus.Hooked, strategy.Status);
            Assert.AreEqual((1, 0, 0), (starts, exits, first.Disposals));
            Assert.AreEqual(failDiscovery ? 2 : 1, attempts);
            if (!failDiscovery)
                Assert.IsTrue(queries >= 2);

            exit.SetResult();
            await draining.Task;
            Assert.AreEqual((1, 1, 0), (starts, exits, first.Disposals));
            drained.SetResult();
            await next.Updated.Task;
            Assert.AreEqual((2, 1, 1), (starts, exits, first.Disposals));
            Assert.AreSame(next, watcher.CurrentProcess);
        }
        finally
        {
            drained.TrySetResult();
            await watcher.DisposeAsync();
        }
        Assert.AreEqual((2, 1, 1, 1), (starts, exits, first.Disposals, next.Disposals));
    }

    [DataTestMethod, Timeout(10000)]
    [DataRow(true)]
    [DataRow(false)]
    public async Task StopJoinsFailingQueryWithoutAnotherTick(bool discovery)
    {
        var strategy = new Strategy();
        strategy.Release.SetResult();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int queries = 0, starts = 0, exits = 0, drains = 0;
        bool Fail()
        {
            queries++;
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            throw new Win32Exception("query interrupted");
        }

        var game = new Game { Query = Fail };
        var watcher = new WindowsProcessWatcher([strategy])
        {
            Discover = _ =>
            {
                if (discovery)
                    Fail();
                return game;
            }
        };
        watcher.ProcessStart += (_, _) => starts++;
        watcher.ProcessExit += (_, _) => exits++;
        watcher.Start(() => { drains++; return Task.CompletedTask; });
        await entered.Task;
        Task stopping = watcher.DisposeAsync().AsTask();
        try
        {
            Assert.IsFalse(stopping.IsCompleted);
        }
        finally
        {
            release.SetResult();
        }
        await stopping;
        await watcher.DisposeAsync();
        int owned = discovery ? 0 : 1;
        Assert.AreEqual((1, owned, 0, owned, owned), (queries, starts, exits, drains, game.Disposals));
    }

    [TestMethod, Timeout(10000)]
    public async Task AccessDeniedSkipsOnlyTheDeniedStrategy()
    {
        var denied = new Strategy("denied");
        var healthy = new Strategy("healthy");
        denied.Release.SetResult();
        healthy.Release.SetResult();
        var game = new Game();
        int deniedAttempts = 0, healthyAttempts = 0;
        await using var watcher = new WindowsProcessWatcher([denied, healthy])
        {
            Discover = strategy =>
            {
                if (strategy == denied)
                {
                    deniedAttempts++;
                    throw new Win32Exception(5);
                }
                // Force a second discovery tick before a game becomes available.
                return ++healthyAttempts == 1 ? null : game;
            }
        };
        watcher.Start(() => Task.CompletedTask);
        await game.Updated.Task;
        Assert.AreSame(game, watcher.CurrentProcess);
        Assert.AreEqual(ProcessStatus.Hooked, healthy.Status);
        Assert.AreEqual((1, 2), (deniedAttempts, healthyAttempts));
    }

    [TestMethod, Timeout(10000)]
    public async Task DrainFailureIsNotTreatedAsAQueryFailure()
    {
        var strategy = new Strategy();
        strategy.Release.SetResult();
        var game = new Game { Query = () => true };
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new WindowsProcessWatcher([strategy]) { Discover = _ => game };
        watcher.Start(() =>
        {
            draining.SetResult();
            throw new InvalidOperationException("drain failed");
        });
        await draining.Task;
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => watcher.DisposeAsync().AsTask());
        Assert.AreEqual(1, game.Disposals);
    }
}

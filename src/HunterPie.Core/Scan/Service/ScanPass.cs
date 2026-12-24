using HunterPie.Core.Architecture;
using HunterPie.Core.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Scan.Service;

// One roster per attachment. Mutations affect the next pass only.
internal sealed class ScanPass(Observable<long>? elapsed = null) : IScanService
{
    private readonly HashSet<Scannable> _members = new();
    private Scannable[]? _snapshot;
    private bool _retired;
    public Observable<long> ElapsedTime { get; } = elapsed ?? new(0);

    public void Retire()
    {
        lock (_members)
        {
            _retired = true;
            _members.Clear();
            _snapshot = null;
        }
    }

    public void Add(Scannable item)
    {
        lock (_members)
            if (!_retired && _members.Add(item))
                _snapshot = null;
    }

    public void Remove(Scannable item)
    {
        lock (_members)
            if (_members.Remove(item))
                _snapshot = null;
    }

    internal Task Pending { get; private set; } = Task.CompletedTask;

    public void Run(CancellationToken token, int width)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        token.ThrowIfCancellationRequested();
        Scannable[] members;
        lock (_members)
            members = _snapshot ??= _members.ToArray();

        Task[]? pending = null;
        for (int start = 0; start < members.Length;)
        {
            int size = Math.Min(width, members.Length - start);
            int count = 0;
            for (int i = 0; i < size; i++)
            {
                if (token.IsCancellationRequested)
                {
                    if (count > 0)
                        Pending = Task.WhenAll(pending![..count]);
                    token.ThrowIfCancellationRequested();
                }
                Task task = members[start + i].ScanAsync();
                if (task.IsCompletedSuccessfully)
                    continue;
                pending ??= new Task[size];
                pending[count++] = task;
            }
            if (count > 0)
            {
                Array.Fill(pending!, Task.CompletedTask, count, pending!.Length - count);
                try
                {
                    Task.WaitAll(pending, token);
                }
                catch (OperationCanceledException)
                {
                    // Interrupt polling immediately, but let the session owner
                    // join every started scanner before disposing its context.
                    Pending = Task.WhenAll(pending);
                    throw;
                }
            }
            start += size;
        }
        token.ThrowIfCancellationRequested();
    }

    // First future deadline. A late wake never causes replay of missed polls.
    public static TimeSpan Delay(TimeSpan period, TimeSpan elapsed, bool fixedRate) =>
        fixedRate ? TimeSpan.FromTicks(period.Ticks - elapsed.Ticks % period.Ticks) : period;
}

using HunterPie.Core.Architecture;
using HunterPie.Core.Domain;
using HunterPie.Core.Scan.Service;
using System.Collections.Generic;

namespace HunterPie.TestSupport;

internal sealed class ManualService : IScanService
{
    public Observable<long> ElapsedTime { get; } = 0;
    public HashSet<Scannable> Active { get; } = new();
    public void Add(Scannable scanner) => Active.Add(scanner);
    public void Remove(Scannable scanner) => Active.Remove(scanner);
}

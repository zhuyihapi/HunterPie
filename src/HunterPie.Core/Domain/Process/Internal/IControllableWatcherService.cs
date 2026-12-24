using HunterPie.Core.Domain.Process.Service;
using System;
using System.Threading.Tasks;

namespace HunterPie.Core.Domain.Process.Internal;

public interface IControllableWatcherService : IProcessWatcherService, IAsyncDisposable
{
    void Start(Func<Task> sessionCompletion);
}
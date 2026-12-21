using HunterPie.Core.Analytics;
using HunterPie.Core.Observability.Logging;
using HunterPie.Domain.Interfaces;
using System;
using System.Threading.Tasks;

namespace HunterPie.Internal.Initializers;

internal class ExceptionCatcherInitializer : IInitializer
{
    private readonly ILogger _logger = LoggerFactory.Create();

    public Task Init()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is not Exception exception)
                return;

            _logger.Error(exception.ToString());
        };

        return Task.CompletedTask;
    }
}
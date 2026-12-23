using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Enums;
using System.IO;
using System.Runtime.CompilerServices;

namespace HunterPie.Core.Observability.Logging;

public static class LoggerFactory
{
    private static readonly LogDispatcher Dispatcher = new(() =>
        ClientConfig.IsInitialized ? (LogLevel)ClientConfig.Config.Development.ClientLogLevel : null);

    public static void Add(ILogWriter writer) => Dispatcher.Add(writer);

    public static ILogger Create([CallerFilePath] string tag = "")
    {
        tag = Path.GetFileNameWithoutExtension(tag);
        tag = tag.EndsWith(".xaml")
            ? tag[0..^5]
            : tag;

        return new TaggeableLogger(Dispatcher, tag);
    }
}

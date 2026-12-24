using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Observability.Logging.Entity;

namespace HunterPie.Core.Observability.Logging;

internal class TaggeableLogger(LogDispatcher dispatcher, string tag) : ILogger
{
    public void Debug(string message) =>
        Write(LogLevel.Debug, LogType.Debug, message);

    public void Info(string message) =>
        Write(LogLevel.Info, LogType.Info, message);

    public void Warning(string message) =>
        Write(LogLevel.Warn, LogType.Warning, message);

    public void Native(string message) =>
        Write(LogLevel.Info, LogType.Native, message);

    public void Error(string message) =>
        Write(LogLevel.Error, LogType.Error, message);

    public void Benchmark(string message) =>
        Write(LogLevel.Info, LogType.Benchmark, message);

    private void Write(LogLevel level, LogType type, string message) =>
        dispatcher.Write(level, type, tag, message);
}

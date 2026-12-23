using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Observability.Logging.Entity;
using HunterPie.Core.Observability.Logging.Internal;
using HunterPie.Core.Observability.Logging.Utils;
using System;
using System.Collections.Generic;
using System.Threading;

namespace HunterPie.Core.Observability.Logging;

/// <summary>
/// Keep the first 64 eligible entries for startup context and the latest 448
/// subsequent entries. Skip tagged strings over 4096 UTF-16 units for replay
/// only (at most 4 MiB of character data). Before configuration, buffer Info+.
/// Raising the threshold filters replay at registration. Lowering it cannot
/// recover discarded messages. Performance CSV output is independent.
/// </summary>
internal sealed class LogDispatcher(Func<LogLevel?> currentLevel)
{
    internal const int StartupCapacity = 64;
    internal const int RecentCapacity = 448;
    internal const int MaxLength = 4096;

    private readonly Lock _gate = new();
    private readonly List<LogMessage> _startup = new(StartupCapacity);
    private readonly Queue<LogMessage> _recent = new(RecentCapacity);
    private readonly List<ILogWriter> _writers = new();

    public void Add(ILogWriter writer)
    {
        // Serialize replay and live delivery so no publication can cross the handoff.
        lock (_gate)
        {
            LogLevel threshold = currentLevel() ?? LogLevel.Info;
            foreach (LogMessage entry in _startup)
                Replay(entry);
            foreach (LogMessage entry in _recent)
                Replay(entry);

            _writers.Add(writer);

            void Replay(LogMessage entry)
            {
                if (entry.Level >= threshold)
                    LoggingUtils.ResolveLoggingFunction(entry.Type, writer)(entry.Message);
            }
        }
    }

    public void Write(LogLevel level, LogType type, string tag, string message)
    {
        lock (_gate)
        {
            LogLevel? threshold = currentLevel();
            if (level < (threshold ?? LogLevel.Info))
                return;

            string text = $"[{tag}] {message}";
            if (text.Length <= MaxLength)
            {
                LogMessage entry = new() { Level = level, Type = type, Message = text };
                if (_startup.Count < StartupCapacity)
                    _startup.Add(entry);
                else
                {
                    if (_recent.Count == RecentCapacity)
                        _recent.Dequeue();
                    _recent.Enqueue(entry);
                }
            }

            if (threshold is null)
                return;

            foreach (ILogWriter writer in _writers)
                LoggingUtils.ResolveLoggingFunction(type, writer)(text);
        }
    }
}

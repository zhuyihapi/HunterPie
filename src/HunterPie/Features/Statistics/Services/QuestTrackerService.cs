using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Events;
using HunterPie.Core.Observability.Logging;
using HunterPie.Domain.Interfaces;
using System;
using System.Threading.Tasks;

namespace HunterPie.Features.Statistics.Services;

internal class QuestTrackerService : IContextInitializer, IDisposable
{
    private readonly ILogger _logger = LoggerFactory.Create();

    private IContext? _context;
    private HuntStatisticsService? _statisticsService;

    private void HookEvents()
    {
        if (_context is null)
            return;

        _context.Game.OnQuestStart += OnQuestStart;
        _context.Game.OnQuestEnd += OnQuestEnd;
    }

    private void UnhookEvents()
    {
        if (_context is null)
            return;

        _context.Game.OnQuestStart -= OnQuestStart;
        _context.Game.OnQuestEnd -= OnQuestEnd;
    }

    private void OnQuestEnd(object? sender, QuestEndEventArgs e)
        => StopTracking();

    private void StopTracking()
    {
        _statisticsService?.Dispose();
        _statisticsService = null;
    }

    private void OnQuestStart(object? sender, IQuest e)
    {
        if (_context is null)
            return;

        bool shouldIgnore = e.Type switch
        {
            QuestType.Hunt
                or QuestType.Slay
                or QuestType.Capture
                or QuestType.Special => false,
            _ => true
        };

        if (shouldIgnore)
            return;

        _logger.Debug($"Quest started (id: {e.Id}, type: {e.Type})");

        StopTracking();
        _statisticsService = new HuntStatisticsService(_context);
    }

    public void Dispose()
    {
        UnhookEvents();
        StopTracking();
        _context = null;
    }

    public Task InitializeAsync(IContext context)
    {
        Dispose();
        _context = context;
        HookEvents();

        return Task.CompletedTask;
    }
}
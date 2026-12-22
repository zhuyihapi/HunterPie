using HunterPie.Core.Observability.Logging;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

// The timer owns discovery work. Only the regular scan may publish completed changes.
// At most one pass owns the reusable buffers, including while waiting for publication.
internal sealed class MonsterDiscoveryScheduler(
    Func<Task> discover, Action publish, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(100);
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly object _gate = new();
    private ITimer? _timer;
    private bool _running;
    private bool _ready;
    private bool _failed;
    private volatile bool _invalidated;
    private volatile bool _disposed;

    public bool ShouldStop => _disposed || _invalidated;

    public void Poll()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            // Start lazily: Scannable registers before the game constructor finishes.
            _timer ??= clock.CreateTimer(Tick, null, TimeSpan.Zero, Period);
            if (!_ready)
                return;

            _ready = false;
            publish();
        }
    }

    private void Tick(object? state)
    {
        lock (_gate)
        {
            if (_disposed || _running || _ready)
                return;
            _running = true;
            _invalidated = false;
        }

        _ = DiscoverAsync();
    }

    private async Task DiscoverAsync()
    {
        bool complete = false;
        try
        {
            await discover().ConfigureAwait(false);
            _failed = false;
            complete = true;
        }
        catch (Exception ex)
        {
            if (!_failed && !ShouldStop)
                _logger.Warning($"Monster discovery failed. Retrying on the next tick. {ex}");
            _failed = true;
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _ready = complete && !ShouldStop;
            }
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _invalidated = true;
            _ready = false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _ready = false;
            _timer?.Dispose();
        }
    }
}

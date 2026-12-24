using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

// The scheduler grants exclusive access to either discovery or publication.
// A stage change makes addresses untrusted until their identity has been published.
internal sealed class MonsterDiscoveryBatch<T>(
    Dictionary<nint, T> tracked,
    Func<T, MHWildsMonsterBasicData> identity,
    Action<nint> remove,
    Action<nint, MHWildsMonsterBasicData> add,
    Action<T, nint>? retained = null)
{
    private readonly HashSet<nint> _recheck = new();
    private readonly HashSet<nint> _removed = new();
    private readonly Dictionary<nint, MHWildsMonsterBasicData> _observed = new();

    public void BeginStage()
    {
        _recheck.Clear();
        _recheck.UnionWith(tracked.Keys);
    }

    public WildsStage? Stage { get; private set; }

    public void Begin(nint[]? addresses, WildsStage? stage = null)
    {
        Stage = stage;
        _removed.Clear();
        _observed.Clear();
        if (addresses == null)
            return;

        foreach (nint address in tracked.Keys)
            if (Array.IndexOf(addresses, address) < 0)
                _removed.Add(address);
    }

    public bool NeedsIdentity(nint address) =>
        !_observed.ContainsKey(address) && (_recheck.Contains(address) || !tracked.ContainsKey(address));

    public void Reject(nint address)
    {
        if (_recheck.Contains(address))
            _removed.Add(address);
    }

    public void Observe(nint address, MHWildsMonsterBasicData data)
    {
        if (data is { IsEnabled: 1, Category: 0 })
        {
            _observed[address] = data;
            if (Stage != null)
                WildsTrace.Current?.Candidate(Stage, address, WildsReason.Accepted, data.Id);
        }
        else
        {
            if (Stage != null)
                WildsTrace.Current?.Candidate(Stage, address,
                    data.IsEnabled != 1 ? WildsReason.Disabled : WildsReason.WrongCategory, data.Id);
            Reject(address);
        }
    }

    public void Publish()
    {
        foreach (nint address in _removed)
        {
            remove(address);
            _recheck.Remove(address);
        }

        foreach (var (address, data) in _observed)
        {
            if (tracked.TryGetValue(address, out var current))
            {
                var old = identity(current);
                if (old.Id == data.Id && old.RoleId == data.RoleId && old.LegendaryId == data.LegendaryId)
                {
                    _recheck.Remove(address);
                    retained?.Invoke(current, address);
                    continue;
                }

                // Unregister the old scanner before constructing its replacement.
                remove(address);
            }
            add(address, data);
            _recheck.Remove(address);
        }
    }
}

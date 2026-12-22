namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

// Only remember confirmed non-monsters that remain present across consecutive polls.
// A new list, a gap in membership or a new game instance invalidates the result.
internal sealed class MonsterCandidateCache
{
    private HashSet<nint> _previous = new();
    private HashSet<nint> _current = new();
    private nint _list;
    private long _refreshAt;

    public void BeginPass(nint list, long milliseconds)
    {
        (_previous, _current) = (_current, _previous);
        _current.Clear();
        if (_list != list || milliseconds >= _refreshAt)
        {
            _previous.Clear();
            _list = list;
            _refreshAt = milliseconds + 200;
        }
    }

    public bool ShouldCheck(nint address)
    {
        if (!_previous.Contains(address))
            return !_current.Contains(address);

        _current.Add(address);
        return false;
    }

    public void Reject(nint address) => _current.Add(address);
}

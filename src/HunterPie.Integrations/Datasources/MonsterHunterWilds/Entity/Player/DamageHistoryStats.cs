namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;

// Session aggregates only. Collapse unexpected slot indices into one bucket.
internal sealed class DamageHistoryStats
{
    private sealed class Totals
    {
        public long Calls, Length, Reads, Failed, Ticks;
        public int MaxLength;
    }

    private readonly Dictionary<(DamageSource Source, int Slot), Totals> _slots = new();

    private long _rejected;

    public void RejectNpc() => Interlocked.Increment(ref _rejected);

    public void Record(DamageSource source, int slot, WildsDamageHistory.Sample sample, TimeSpan elapsed)
    {
        var key = (source, slot is >= 0 and < 10 ? slot : -1);
        lock (_slots)
        {
            if (!_slots.TryGetValue(key, out var totals))
                _slots.Add(key, totals = new());
            totals.Calls++;
            totals.Length += sample.Length;
            totals.MaxLength = Math.Max(totals.MaxLength, sample.Length);
            totals.Reads += sample.Reads;
            totals.Failed += sample.Failed;
            totals.Ticks += elapsed.Ticks;
        }
    }

    internal string[] Summary()
    {
        lock (_slots)
            return _slots.Select(pair =>
            {
                var t = pair.Value;
                return FormattableString.Invariant($"Wilds history {pair.Key.Source} slot={pair.Key.Slot} calls={t.Calls} entries={t.Length} max={t.MaxLength} reads={t.Reads} failed={t.Failed} elapsed_ms={TimeSpan.FromTicks(t.Ticks).TotalMilliseconds:F3}");
            }).Concat(_rejected == 0 ? [] : new[] { $"Wilds NPC rejected before history={_rejected}" }).ToArray();
    }
}

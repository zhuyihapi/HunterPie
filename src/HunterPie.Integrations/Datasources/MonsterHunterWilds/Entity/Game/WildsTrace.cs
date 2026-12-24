using System.Runtime.CompilerServices;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;
using HunterPie.Core.Game.Enums;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

// No user-provided strings or process identifiers in the recorder contract.
internal enum WildsStep { Stage, Snapshot, Candidate, Publication, Initialization, Health, AI, Spawn, LockOnContext, LockOnCamera, LockOn, Target, Binding, Selection, Widget, Bar, Loss }
internal enum WildsReason
{
    Entered, Empty, Populated, MissingList, HeaderUnavailable, InvalidCount, MissingElements, PayloadUnavailable,
    NullEntry, MagicUnavailable, WrongMagic, MissingBasicData, BasicReadFailed, Disabled, WrongCategory, Accepted,
    Published, Retained, Removed, Initialized, AwaitingHealth, ValidHealth, Death, Capture, DeathBeforeInit,
    ContextUnavailable, ContextValid, CameraChainUnavailable, CameraReadFailed, CameraEmpty, CameraTarget, TargetUnavailable,
    CaptureBeforeInit, SpawnSent, SuppressedTerminal, TargetSelf, TargetOther, TargetNone, Alive, NotAlive,
    Selected, NoSelection, OtherSelected, TargetOnly, NoHealth, WidgetMissing, WidgetHidden, WidgetVisible, OverlayDisabled,
    WidgetDisabled, HudOpen, Unfocused, BarDisabled, CompactList, BarVisible, Dropped
}

internal sealed class WildsStage(int id)
{
    public int Id { get; } = id;
}

// Reference identity distinguishes simultaneous monsters of the same species.
// No entity retains a recorder, a game object or a candidate address.
internal sealed class WildsEntity(WildsStage stage, int monsterId)
{
    public WildsStage Stage { get; } = stage;
    public int MonsterId { get; } = monsterId;
}

internal readonly record struct WildsRow(DateTime First, DateTime Last, int Stage, long Epoch,
    long Entity, int? MonsterId, WildsStep Step, WildsReason Reason, long Count);

// One opt-in local recorder. Sources read Current at observation time, never
// keeping a recording alive from an asynchronous discovery or UI callback.
internal sealed class WildsTrace(TimeProvider clock)
{
    internal DamageHistoryStats Damage { get; } = new();
    internal const int Capacity = 2048;
    private const int Reserved = 256;
    private static WildsTrace? _current;
    public static WildsTrace? Current => Volatile.Read(ref _current);

    private sealed class Identity(long key)
    {
        public long Key { get; } = key;
        public readonly Dictionary<WildsStep, WildsReason> States = new();
    }

    private readonly object _gate = new();
    private readonly ConditionalWeakTable<WildsStage, Identity> _epochs = new();
    private readonly ConditionalWeakTable<WildsEntity, Identity> _entities = new();
    private long _epoch, _key;
    private WildsStage? _pass;
    private sealed class Slot(long key)
    {
        public long Key { get; } = key;
        public WildsReason? Reason;
        public int? Id;
        public WildsRow? Pending;
    }

    private readonly Dictionary<nint, Slot> _candidates = new();
    private readonly HashSet<nint> _present = new();
    private readonly Dictionary<(long Epoch, long Key, WildsStep Step), int> _last = new();
    private List<WildsRow> _rows = new();
    private long _lost;
    private DateTime _firstLoss, _lastLoss;
    private bool _stopped;

    public void Start()
    {
        if (Interlocked.CompareExchange(ref _current, this, null) != null)
            throw new InvalidOperationException("A Wilds trace is already active.");
    }

    public void Stop()
    {
        Interlocked.CompareExchange(ref _current, null, this);
        lock (_gate)
        {
            _stopped = true;
            ResetCandidates();
            _present.Clear();
        }
    }

    public void Enter(WildsStage stage)
    {
        lock (_gate)
            if (!_stopped)
            {
                if (_pass != stage)
                    ResetCandidates();
                Epoch(stage);
            }
    }

    private Identity Epoch(WildsStage stage)
    {
        if (_epochs.TryGetValue(stage, out var known))
            return known;
        var identity = new Identity(++_epoch);
        _epochs.Add(stage, identity);
        Append(stage.Id, _epoch, 0, null, WildsStep.Stage, WildsReason.Entered);
        return identity;
    }

    public void Snapshot(WildsStage stage, nint[]? entries, WildsReason unavailable)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            if (_pass != stage)
                ResetCandidates();
            _pass = stage;
            if (entries != null)
            {
                // The game reader caps a list at 700. Forget departed candidates
                // so the same slot can represent a different entity later.
                _present.Clear();
                _present.UnionWith(entries);
                foreach (var address in _candidates.Keys)
                    if (!_present.Contains(address))
                    {
                        Drain(_candidates[address]);
                        _candidates.Remove(address);
                    }
            }
            Append(stage.Id, Epoch(stage).Key, 0, null, WildsStep.Snapshot, entries switch
            {
                null => unavailable,
                [] => WildsReason.Empty,
                _ => WildsReason.Populated
            });
        }
    }

    public void Candidate(WildsStage stage, nint address, WildsReason reason, int? id = null)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            if (!_candidates.TryGetValue(address, out var slot))
            {
                if (_candidates.Count >= 700)
                {
                    Lose(clock.GetUtcNow().UtcDateTime);
                    return;
                }
                _candidates.Add(address, slot = new(++_key));
            }
            long epoch = Epoch(stage).Key;
            // Keep grouping into the first row until it has been delivered.
            // Thereafter retain only one range per slot across timer ticks.
            if (reason != WildsReason.Accepted && slot.Reason == reason && slot.Id == id &&
                !_last.ContainsKey((epoch, slot.Key, WildsStep.Candidate)))
            {
                var now = clock.GetUtcNow().UtcDateTime;
                slot.Pending = slot.Pending is { } row
                    ? row with { Last = now, Count = row.Count + 1 }
                    : new(now, now, stage.Id, epoch, slot.Key, id, WildsStep.Candidate, reason, 1);
                return;
            }
            Drain(slot);
            slot.Reason = Append(stage.Id, epoch, slot.Key, id, WildsStep.Candidate, reason) ? reason : null;
            slot.Id = id;
        }
    }

    public void Publish(WildsEntity entity, nint address, bool retained)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            if (_candidates.Remove(address, out var slot))
            {
                Drain(slot);
                _entities.TryAdd(entity, new(slot.Key));
            }
            Observe(entity, WildsStep.Publication, retained ? WildsReason.Retained : WildsReason.Published);
        }
    }

    public void Observe(WildsEntity? entity, WildsStep step, WildsReason reason)
    {
        if (entity == null)
            return;
        lock (_gate)
        {
            if (_stopped)
                return;
            if (!_entities.TryGetValue(entity, out var identity))
                _entities.Add(entity, identity = new(++_key));
            if (identity.States.TryGetValue(step, out var prior) && prior == reason)
                return;
            if (Append(entity.Stage.Id, Epoch(entity.Stage).Key, identity.Key, entity.MonsterId, step, reason))
                identity.States[step] = reason;
        }
    }

    public void Health(WildsEntity? entity, float current, float maximum) =>
        Observe(entity, WildsStep.Health, current > 0 && maximum > 0 && float.IsFinite(current) && float.IsFinite(maximum)
            ? WildsReason.ValidHealth : WildsReason.AwaitingHealth);

    public void Spawn(WildsEntity? entity, bool terminal) =>
        Observe(entity, WildsStep.Spawn, terminal ? WildsReason.SuppressedTerminal : WildsReason.SpawnSent);

    public void TargetState(WildsEntity? entity, Target target, bool adapted) =>
        Observe(entity, adapted ? WildsStep.Target : WildsStep.LockOn, target switch
        {
            Target.Self => WildsReason.TargetSelf,
            Target.Another => WildsReason.TargetOther,
            _ => WildsReason.TargetNone
        });

    public void Terminal(WildsEntity? entity, bool capture, bool initialized) =>
        Observe(entity, WildsStep.AI, capture
            ? initialized ? WildsReason.Capture : WildsReason.CaptureBeforeInit
            : initialized ? WildsReason.Death : WildsReason.DeathBeforeInit);

    public void Widget(WildsStage stage, WildsReason reason)
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            var epoch = Epoch(stage);
            var states = epoch.States;
            if (states.TryGetValue(WildsStep.Widget, out var prior) && prior == reason)
                return;
            if (Append(stage.Id, epoch.Key, 0, null, WildsStep.Widget, reason))
                states[WildsStep.Widget] = reason;
        }
    }

    private bool Append(int stage, long epoch, long key, int? id, WildsStep step, WildsReason reason)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        var index = (epoch, key, step);
        if (_last.TryGetValue(index, out int at))
        {
            var prior = _rows[at];
            if (prior.Reason == reason && prior.MonsterId == id)
            {
                _rows[at] = prior with { Last = now, Count = prior.Count + 1 };
                return true;
            }
        }
        bool routine = step == WildsStep.Candidate && reason != WildsReason.Accepted;
        if (_rows.Count >= (routine ? Capacity - Reserved : Capacity))
        {
            Lose(now);
            return false;
        }
        _last[index] = _rows.Count;
        _rows.Add(new(now, now, stage, epoch, key, id, step, reason, 1));
        return true;
    }

    private void Lose(DateTime now)
    {
        if (_lost++ == 0)
            _firstLoss = now;
        _lastLoss = now;
    }

    private void ResetCandidates()
    {
        foreach (var slot in _candidates.Values)
            Drain(slot);
        _candidates.Clear();
    }

    private void Drain(Slot slot)
    {
        if (slot.Pending is not { } row)
            return;
        slot.Pending = null;
        if (_rows.Count < Capacity - Reserved)
            _rows.Add(row);
        else
        {
            if (_lost == 0 || row.First < _firstLoss)
                _firstLoss = row.First;
            if (_lost == 0 || row.Last > _lastLoss)
                _lastLoss = row.Last;
            _lost += row.Count;
        }
    }

    public List<WildsRow>? Take(bool flush = false)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var slot in _candidates.Values)
                if (slot.Pending is { } row && (flush || now - row.First >= TimeSpan.FromMinutes(1)))
                    Drain(slot);
            if (_rows.Count == 0 && _lost == 0)
                return null;
            var snapshot = _rows;
            _rows = new();
            _last.Clear();
            if (_lost > 0)
                snapshot.Add(new(_firstLoss, _lastLoss, -1, 0, 0, null, WildsStep.Loss, WildsReason.Dropped, _lost));
            _lost = 0;
            return snapshot;
        }
    }
}

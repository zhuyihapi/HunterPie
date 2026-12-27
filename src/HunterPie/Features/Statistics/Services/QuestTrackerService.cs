using HunterPie.Core.Client;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Events;
using HunterPie.Domain.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HunterPie.Features.Statistics.Services;

internal sealed class QuestTrackerService : IContextInitializer, IDisposable
{
    private IGame? _game;
    private GameProcessType _type;
    private IQuest? _quest;
    private readonly Dictionary<IPartyMember, Contribution> _team = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IPartyMember> _observed = new(ReferenceEqualityComparer.Instance);
    private readonly List<(double Time, Contribution[] Team)> _samples = [];
    private Task _pending = Task.CompletedTask;
    internal HuntArchive Archive { get; init; } = HuntArchive.Local;

    public Task InitializeAsync(IContext context)
    {
        Dispose();
        _game = context.Game;
        _type = context.Process.Type;
        _game.OnTimeElapsedChange += Tick;
        _game.OnQuestStart += Start;
        _game.OnQuestEnd += End;
        _game.Player.Party.OnMemberJoin += Join;
        _game.Player.Party.OnMemberLeave += Leave;
        if (_game.Quest is { Status: QuestStatus.InProgress } quest) Start(_game, quest);
        return Task.CompletedTask;
    }

    private void Start(object? sender, IQuest quest)
    {
        if (_game == null || ReferenceEquals(_quest, quest)) return;
        Clear();
        if (quest.Type == QuestType.Delivery) return;
        _quest = quest;
        foreach (var member in _game.Player.Party.Members)
            Join(null, member);
        Sample(_game.TimeElapsed);
    }

    private void Tick(object? sender, TimeElapsedChangeEventArgs e) => Sample(e.TimeElapsed);

    private void Sample(double time)
    {
        if (_quest == null || !double.IsFinite(time) || time < 0) return;
        lock (_team)
        {
            if (_quest == null || _samples.Count >= 3600 ||
                (_samples.Count > 0 && time - _samples[^1].Time < 2)) return;
            // Contributions are immutable. Keep references until the final roster is known.
            _samples.Add((time, _team.Values.ToArray()));
        }
    }

    private DamageSample[]? Timeline(Contribution[] roster, double duration)
    {
        var points = new List<DamageSample>();
        foreach (var (time, team) in _samples)
        {
            if (time >= duration) break;
            var values = new int[roster.Length];
            foreach (var m in team)
            {
                int i = Array.FindIndex(roster, r => r.Slot == m.Slot && r.Type == m.Type && r.Name == m.Name);
                if (i >= 0) values[i] = Math.Max(values[i], m.Damage);
            }
            points.Add(new(time, values));
        }
        if (points.Count < 2) return null;
        points.Add(new(duration, roster.Select(m => m.Damage).ToArray()));
        return points.ToArray();
    }

    private void Join(object? sender, IPartyMember member)
    {
        lock (_team)
        {
            if (_quest == null || !_observed.Add(member)) return;
        }
        member.OnDamageDealt += Damage;
        Damage(null, member);
    }

    private void Damage(object? sender, IPartyMember member)
    {
        // Native damage updates may run concurrently with the game scan.
        // Never hold the snapshot lock when subscribing to or removing an event.
        lock (_team)
        {
            if (!_observed.Contains(member)) return;
            int value = Math.Max(0, member.Damage);
            if (_team.TryGetValue(member, out var old)) value = Math.Max(value, old.Damage);
            _team[member] = new(member.Name ?? "", member.Slot, member.Type, member.Weapon, value, member.IsMyself);
        }
    }

    private void Leave(object? sender, IPartyMember member)
    {
        Damage(sender, member);
        lock (_team)
        {
            if (!_observed.Remove(member)) return;
        }
        member.OnDamageDealt -= Damage;
    }

    private void End(object? sender, QuestEndEventArgs e)
    {
        if (_game == null || _quest == null || !ReferenceEquals(_quest, e.Quest)) return;
        try
        {
            Contribution[] snapshot;
            DamageSample[]? timeline;
            double duration = Math.Max(0, e.TimeElapsed.TotalSeconds);
            lock (_team)
            {
                foreach (var member in _observed) Damage(null, member);
                snapshot = _team.Values.GroupBy(m => (m.Slot, m.Type, m.Name))
                    .Select(group => group.OrderByDescending(m => m.Damage).First())
                    .OrderByDescending(m => m.Damage).ThenBy(m => m.Slot).ToArray();
                timeline = Timeline(snapshot, duration);
            }
            bool hide = ClientConfigHelper.GetOverlayConfigFrom(_type).DamageMeterWidget.ShouldBlurNames.Value;
            var members = snapshot
                .Select(m => hide ? m with { Name = "" } : m).ToArray();
            string name = _quest.Name;
            if (string.IsNullOrWhiteSpace(name))
                name = string.Join(" · ", _game.Monsters.Select(m => m.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Take(3));
            _pending = Archive.Append(_type, new Hunt(DateTimeOffset.UtcNow, _quest.Id, name,
                _quest.Stars, e.Status, duration, _quest.Deaths, members, timeline));
        }
        finally { Clear(); }
    }

    private void Clear()
    {
        IPartyMember[] observed;
        lock (_team)
        {
            _quest = null;
            observed = _observed.ToArray();
            _observed.Clear();
            _team.Clear();
            _samples.Clear();
        }
        foreach (var member in observed) member.OnDamageDealt -= Damage;
    }

    public void Dispose()
    {
        if (_game == null) return;
        _game.OnTimeElapsedChange -= Tick;
        _game.OnQuestStart -= Start;
        _game.OnQuestEnd -= End;
        _game.Player.Party.OnMemberJoin -= Join;
        _game.Player.Party.OnMemberLeave -= Leave;
        Clear();
        _game = null;
        _pending.GetAwaiter().GetResult();
    }
}

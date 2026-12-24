using HunterPie.Core.Game.Entity.Enemy;
using System.Runtime.CompilerServices;

namespace HunterPie.Integrations.Datasources.Common.Entity.Enemy;

// The scanner can observe a terminal signal before any widget subscribes.
// Identity is the instance, never an address, species or reusable roster slot.
internal sealed class MonsterLifetime
{
    private static readonly ConditionalWeakTable<IMonster, MonsterLifetime> Instances = new();

    public static MonsterLifetime For(IMonster monster) => Instances.GetValue(monster, static _ => new());

    private volatile bool _terminal;
    public bool IsTerminal => _terminal;
    public void End() => _terminal = true;
}

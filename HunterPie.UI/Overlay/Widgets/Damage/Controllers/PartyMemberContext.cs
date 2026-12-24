using HunterPie.Core.Game.Events;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.List;
using HunterPie.UI.Overlay.Widgets.Damage.ViewModels;

namespace HunterPie.UI.Overlay.Widgets.Damage.Controllers;

#nullable enable
internal class PartyMemberContext
{
    public required PlayerViewModel ViewModel { get; init; }
    public required DamagePlot Plot { get; init; }
    public IPlayerStatus? Status { get; init; }
    public double JoinedAt { get; set; }
    public double FirstHitAt { get; set; }
    public required SlidingWindow<int> DamageHistory { get; set; }

    public void OnAffinityChanged(object? sender, SimpleValueChangeEventArgs<double> e)
    {
        ViewModel.Affinity = e.NewValue;
    }

    public void OnElementalDamageChanged(object? sender, SimpleValueChangeEventArgs<double> e)
    {
        ViewModel.ElementalDamage = e.NewValue;
    }

    public void OnRawDamageChanged(object? sender, SimpleValueChangeEventArgs<double> e)
    {
        ViewModel.RawDamage = e.NewValue;
    }
}

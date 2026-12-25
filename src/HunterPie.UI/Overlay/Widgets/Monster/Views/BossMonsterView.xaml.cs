using HunterPie.UI.Controls.Progress;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System.Windows.Controls;

namespace HunterPie.UI.Overlay.Widgets.Monster.Views;

/// <summary>
/// Interaction logic for BossMonsterView.xaml
/// </summary>
public partial class BossMonsterView : UserControl
{
    public BossMonsterView()
    {
        InitializeComponent();
        // Interpolate damage within a target, never between unrelated health pools.
        HealthGauge.DataContextChanged += (_, change) =>
        {
            HealthGauge.BeginAnimation(Gauge.AnimatedCurrentProperty, null);
            HealthGauge.AnimatedCurrent = change.NewValue is BossMonsterViewModel monster ? monster.Health : 0;
        };
        if (Diagnostics.HudTiming.Enabled)
            _ = new HealthPresentation(HealthGauge);
    }
}
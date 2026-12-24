using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.UI.Overlay.Enums;
using HunterPie.UI.Overlay.ViewModels;
using System;
using System.Collections.ObjectModel;

namespace HunterPie.UI.Overlay.Widgets.Abnormality.ViewModel;

public class AbnormalityBarViewModel(AbnormalityWidgetConfig settings) : WidgetViewModel(settings, settings.Name, WidgetType.ClickThrough)
{
    public ObservableCollection<AbnormalityViewModel> Abnormalities { get; set => SetValue(ref field, value); } = new();

    public AbnormalityWidgetConfig Config { get; } = settings;

    public void SortAbnormalities()
    {
        SortBy mode = Config.SortByAlgorithm.Value;
        if (mode == SortBy.Off)
            return;

        // Most ticks preserve order. Move only displaced items and keep ties stable.
        for (int i = 1; i < Abnormalities.Count; i++)
        {
            double timer = Abnormalities[i].Timer;
            int target = i;
            while (target > 0)
            {
                int comparison = Abnormalities[target - 1].Timer.CompareTo(timer);
                if (mode == SortBy.Lowest ? comparison <= 0 : comparison >= 0)
                    break;
                target--;
            }

            if (target != i)
                Abnormalities.Move(i, target);
        }
    }
}

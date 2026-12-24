using HunterPie.UI.Architecture.Bindings;
using HunterPie.UI.Settings.Converter.Model;
using HunterPie.UI.Settings.ViewModels;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace HunterPie.UI.Settings.Presentation;

public sealed class ConfigurationPropertyStyleSelector : StyleSelector
{
    private readonly Style _plain = CreateStyle(null);
    private readonly ConditionalWeakTable<ConfigurationPropertyViewModel, Style> _styles = new();

    public override Style SelectStyle(object item, DependencyObject container)
        => item is ConfigurationPropertyViewModel { Conditions.Count: > 0 } property
            ? _styles.GetValue(property, CreateStyle)
            : _plain;

    private static Style CreateStyle(ConfigurationPropertyViewModel property)
    {
        var style = new Style(typeof(ContentPresenter));
        var visible = new MultiDataTrigger();
        visible.Conditions.Add(new Condition(new Binding(nameof(ConfigurationPropertyViewModel.IsMatch)), true));
        if (property != null)
        {
            foreach (PropertyCondition condition in property.Conditions)
                visible.Conditions.Add(new Condition(Binder.Create(condition.Property), condition.Value));
        }

        // Keep a usable hit target and a non-trivial first measure before headers appear.
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));
        style.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        visible.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        style.Triggers.Add(visible);
        return style;
    }
}

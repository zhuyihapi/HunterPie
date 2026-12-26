using HunterPie.DI;
using HunterPie.UI.Main.Navigators;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.SideBar.ViewModels;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Data;

internal static partial class Program
{
    private static void CheckSidebar()
    {
        Assembly.Load("HunterPie.Platforms");
        Assembly.Load("HunterPie.Integrations");
        DependencyProvider.LoadModules();
        var body = DependencyContainer.Get<MainBodyViewModel>();
        var sidebar = DependencyContainer.Get<SideBarViewModel>();
        var items = new ItemsControl { DataContext = sidebar };
        items.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(sidebar.Elements)));
        ISideBarViewModel[] expected = [
            DependencyContainer.Get<SettingsSideBarViewModel>(),
            DependencyContainer.Get<ConsoleSideBarViewModel>(),
            DependencyContainer.Get<ThemeSideBarViewModel>()
        ];
        Check(body.SideBarViewModel == sidebar && items.ItemsSource == sidebar.Elements &&
            items.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.Status == BindingStatus.Active,
            "Sidebar binding shares the shell collection");

        CheckRecordingModes();
        int changes = 0;
        body.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(body.NavigationViewModel))
                changes++;
        };
        for (int i = 0; i <= 9; i++)
        {
            int selected = i % expected.Length;
            var action = i == 0 ? DependencyContainer.Get<NavigatorController>().SetupAsync()
                : ((ISideBarViewModel)items.Items[selected]).ExecuteAsync();
            Until(() => action.IsCompleted, "Sidebar navigation");
            action.GetAwaiter().GetResult();
            Check(items.Items.Count == 3 && changes == i + 1 &&
                body.NavigationViewModel?.GetType() == expected[selected].Type, "One page per sidebar action");
            for (int j = 0; j < expected.Length; j++)
                Check(items.Items[j] == expected[j] && expected[j].IsSelected == (selected == j),
                    "Sidebar order, identity and selection");
        }
    }
}

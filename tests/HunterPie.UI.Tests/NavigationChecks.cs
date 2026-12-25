using HunterPie.DI;
using HunterPie.Features.Settings.ViewModels;
using HunterPie.Internal.Initializers;
using HunterPie.UI.Controls.Settings.Abnormality.ViewModels;
using HunterPie.UI.Controls.Settings.Monsters.ViewModels;
using HunterPie.UI.Main.Navigators;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.Navigation;
using HunterPie.UI.Settings.ViewModels.Internal;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Data;

internal static partial class Program
{
    private static void CheckNavigation()
    {
        Assembly.Load("HunterPie.Platforms");
        Assembly.Load("HunterPie.Integrations");
        DependencyProvider.LoadModules();
        new NavigationTemplatesInitializer().Init().GetAwaiter().GetResult();
        var shell = DependencyContainer.Get<MainViewModel>();
        var body = shell.ContentViewModel;
        var buttons = body.SideBarViewModel.Elements;
        var navigator = DependencyContainer.Get<IBodyNavigator>();
        var controller = DependencyContainer.Get<NavigatorController>();
        var content = new ContentControl { DataContext = body };
        content.SetBinding(ContentControl.ContentProperty, new Binding(nameof(body.NavigationViewModel)));
        Check(body == DependencyContainer.Get<MainBodyViewModel>() &&
            NavigationProvider.FindBy(body.GetType()) != null, "Shell uses the registered body and template");

        int changes = 0;
        body.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(body.NavigationViewModel))
                changes++;
        };

        void Verify(object page, int count)
        {
            Check(content.Content == page && changes == count &&
                NavigationProvider.FindBy(page.GetType()) != null &&
                buttons.All(b => b.IsSelected == (b.Type == page.GetType())),
                "Bound page, template, selection and transition count");
        }

        navigator.Return();
        controller.SetupAsync().GetAwaiter().GetResult();
        controller.SetupAsync().GetAwaiter().GetResult();
        var settings = (SettingsViewModel)content.Content;
        var properties = settings.Categories.OfType<ConfigurationCategoryTab>()
            .SelectMany(tab => tab.Category.Groups).First().Properties;
        var draft = new StringPropertyViewModel(new(""))
        {
            Name = "Draft", Description = "", Group = "", RequiresRestart = false, Conditions = []
        };
        properties.Add(draft);
        draft.String.Value = "unsaved";
        settings.CurrentTabIndex = 2;
        Verify(settings, 1);

        var monsters = new MonsterConfigurationsViewModel(new([], []), new(), [], navigator);
        navigator.Push(monsters);
        Verify(monsters, 2);
        monsters.Return();
        navigator.Return();
        Verify(settings, 3);
        Check(settings.CurrentTabIndex == 2 && properties.Contains(draft) && draft.String.Value == "unsaved", "Monster editor preserves parent state");

        var tray = new AbnormalityWidgetSettingsViewModel(new("", "", "", "", []), [new()], new(), navigator);
        navigator.Push(tray);
        Verify(tray, 4);
        tray.ExitScreen();
        Verify(settings, 5);
        Check(settings.CurrentTabIndex == 2 && properties.Contains(draft) && draft.String.Value == "unsaved", "Abnormality editor preserves parent state");

        navigator.Push(monsters);
        buttons[1].ExecuteAsync().GetAwaiter().GetResult();
        var console = content.Content;
        Check(console.GetType() == buttons[1].Type, "Console replaces nested settings");
        navigator.Return();
        Verify(console, 7);
        buttons[0].ExecuteAsync().GetAwaiter().GetResult();
        navigator.Return();
        Verify(settings, 8);
        properties.Remove(draft);

        var theme = buttons[2].ExecuteAsync();
        Until(() => theme.IsCompleted, "Theme navigation");
        theme.GetAwaiter().GetResult();
        Check(content.Content.GetType() == buttons[2].Type, "Theme replaces settings");
        Verify(content.Content, 9);
    }
}

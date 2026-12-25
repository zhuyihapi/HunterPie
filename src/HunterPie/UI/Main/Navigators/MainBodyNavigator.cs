using HunterPie.UI.Architecture;
using HunterPie.UI.Main.ViewModels;
using HunterPie.UI.Navigation;
using System;
using System.Collections.Generic;

namespace HunterPie.UI.Main.Navigators;

internal class MainBodyNavigator : IBodyNavigator
{
    private readonly Stack<ViewModel> _parents = new();
    private MainBodyViewModel? _body;

    private MainBodyViewModel Body => _body ?? throw new InvalidOperationException("Shell is not initialized.");

    internal void Attach(MainBodyViewModel body) => _body = body;

    public void Navigate(ViewModel viewModel)
    {
        _parents.Clear();
        Show(viewModel);
    }

    public void Push(ViewModel viewModel)
    {
        if (Body.NavigationViewModel is { } current)
        {
            if (ReferenceEquals(current, viewModel))
                return;

            _parents.Push(current);
        }

        Show(viewModel);
    }

    public void Return()
    {
        if (_parents.TryPop(out ViewModel? parent))
            Show(parent);
    }

    private void Show(ViewModel page)
    {
        Body.NavigationViewModel = page;
        foreach (var button in Body.SideBarViewModel.Elements)
            button.IsSelected = button.Type == page.GetType();
    }
}

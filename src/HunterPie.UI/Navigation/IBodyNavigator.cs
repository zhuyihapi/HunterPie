using HunterPie.UI.Architecture;

namespace HunterPie.UI.Navigation;

public interface IBodyNavigator
{
    /// <summary>Replace the root page and discard its history.</summary>
    void Navigate(ViewModel viewModel);

    /// <summary>Open a child page while retaining the current page for Return.</summary>
    void Push(ViewModel viewModel);

    void Return();
}

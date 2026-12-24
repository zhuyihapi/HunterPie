using HunterPie.Core.Client;
using HunterPie.UI.Architecture;

namespace HunterPie.UI.Header.ViewModels;

internal class HeaderViewModel : ViewModel
{
    public string Version { get; set => SetValue(ref field, value); } = $"v{ClientInfo.Version} · Offline";
    public bool IsAdmin { get; set => SetValue(ref field, value); } = ClientInfo.IsAdmin;

}
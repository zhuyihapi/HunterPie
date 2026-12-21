using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Remote;
using System.Threading.Tasks;

namespace HunterPie.UI.Architecture.Adapter;

public class MonsterIconAdapter
{
    public static Task<string> UriFrom(GameType game, int monsterId) =>
        CDN.GetMonsterIconUrl($"{game}_{monsterId:00}");
}

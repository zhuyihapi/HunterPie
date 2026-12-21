using HunterPie.Core.Client;
using System.IO;
using System.Threading.Tasks;

namespace HunterPie.Core.Remote;

public static class CDN
{
    public static Task<string?> GetMonsterIconUrl(string imageName)
    {
        string path = ClientInfo.GetPathFor($"Assets/Monsters/Icons/{imageName}.png");
        return Task.FromResult(File.Exists(path) ? path : null);
    }

    public static Task<string> GetAsset(string uri) => Task.FromResult(string.Empty);

    public static Task GetFile(string path, string outPath) => Task.CompletedTask;
}

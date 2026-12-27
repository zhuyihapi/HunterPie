using HunterPie.Core.Client;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Enums;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace HunterPie.Features.Statistics.Services;

internal record Contribution(string Name, int Slot, MemberType Type, Weapon Weapon, int Damage, bool Self);

internal record DamageSample(double Seconds, int[] Values);

internal record Hunt(DateTimeOffset Ended, int Id, string Name, int Stars, QuestStatus Result,
    double Seconds, int Deaths, Contribution[] Members, DamageSample[]? Timeline = null)
{
    [JsonIgnore]
    public long Total => Members.Sum(m => (long)m.Damage);
    public double Dps(long damage) => Seconds > 0 ? damage / Seconds : 0;
    public double Share(int damage) => Total > 0 ? (double)damage / Total : 0;
}

internal sealed class HuntArchive(string root)
{
    public static HuntArchive Local { get; } = new(ClientInfo.GetPathFor("Hunts"));
    private readonly object _gate = new();
    private Task _writes = Task.CompletedTask;
    public event Action<GameProcessType>? Changed;
    public bool WriteFailed { get; private set; }

    private string FileName(GameProcessType game) => Path.Combine(root, $"{game}.v1.json");

    private Hunt[] Read(GameProcessType game)
    {
        string path = FileName(game);
        if (!File.Exists(path)) return [];
        var items = JsonSerializer.Deserialize<Hunt[]>(File.ReadAllBytes(path));
        if (items == null || items.Any(h => h?.Members == null || h.Name == null ||
            h.Members.Any(m => m?.Name == null || m.Damage < 0)))
            throw new JsonException();
        return items;
    }

    public async Task<Hunt[]> LoadAsync(GameProcessType game)
    {
        Task pending;
        lock (_gate) pending = _writes;
        await pending.ConfigureAwait(false);
        return await Task.Run(() => Read(game)).ConfigureAwait(false);
    }

    public Task Append(GameProcessType game, Hunt hunt)
    {
        lock (_gate)
        {
            return _writes = _writes.ContinueWith(_ =>
            {
                try
                {
                    Directory.CreateDirectory(root);
                    var recent = Read(game).Prepend(hunt).Take(100).ToArray();
                    string path = FileName(game);
                    File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(recent));
                    File.Move(path + ".tmp", path, true);
                    WriteFailed = false;
                }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
                {
                    WriteFailed = true;
                }
                Changed?.Invoke(game);
            }, TaskScheduler.Default);
        }
    }
}

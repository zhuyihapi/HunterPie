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
    public Guid RecordId { get; init; }

    [JsonIgnore]
    public long Total => Members.Sum(m => (long)m.Damage);
    public double Dps(long damage) => Seconds > 0 ? damage / Seconds : 0;
    public double Share(int damage) => Total > 0 ? (double)damage / Total : 0;
}

internal sealed class HuntArchive(string root, string? legacyRoot = null)
{
    public static HuntArchive Local { get; } = new(ConfigHelper.GetFullPath("Hunts"), ClientInfo.GetPathFor("Hunts"));
    private readonly object _gate = new();
    private Task _writes = Task.CompletedTask;
    public event Action<GameProcessType>? Changed;
    public bool WriteFailed { get; private set; }

    private string FileName(GameProcessType game) => Path.Combine(root, $"{game}.v1.json");

    private Hunt[] Read(GameProcessType game)
    {
        string path = FileName(game);
        bool import = !File.Exists(path);
        string source = import && legacyRoot != null ? Path.Combine(legacyRoot, Path.GetFileName(path)) : path;
        if (!File.Exists(source)) return [];
        var items = JsonSerializer.Deserialize<Hunt[]>(File.ReadAllBytes(source));
        if (items == null || items.Any(h => h?.Members == null || h.Name == null ||
            h.Members.Any(m => m?.Name == null || m.Damage < 0)))
            throw new JsonException();
        // Legacy rows have no key. Never identify a deletion by list index or quest ID.
        var keys = new System.Collections.Generic.HashSet<Guid>();
        bool changed = import;
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i].RecordId != Guid.Empty && keys.Add(items[i].RecordId)) continue;
            items[i] = items[i] with { RecordId = Guid.NewGuid() };
            changed = true;
        }
        if (changed) Save(game, items, !import);
        return items;
    }

    private void Save(GameProcessType game, Hunt[] items, bool overwrite = true)
    {
        Directory.CreateDirectory(root);
        string temp = Path.Combine(root, Path.GetRandomFileName());
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(items));
            File.Move(temp, FileName(game), overwrite);
        }
        finally { File.Delete(temp); }
    }

    // Serialize reads (including first-time migration), appends and removals.
    private Task<T> Queue<T>(Func<T> work)
    {
        lock (_gate)
        {
            var next = _writes.ContinueWith(_ => work(), TaskScheduler.Default);
            _writes = next;
            return next;
        }
    }

    public Task<Hunt[]> LoadAsync(GameProcessType game) => Queue(() => Read(game));

    public Task Append(GameProcessType game, Hunt hunt) =>
        Update(game, items => items.Prepend(hunt with { RecordId = Guid.NewGuid() }).Take(100).ToArray());

    public Task<bool> DeleteAsync(GameProcessType game, Guid[] selected)
    {
        var ids = selected.ToHashSet();
        // Keep an empty array on disk so clearing history cannot trigger another import.
        return Update(game, items => items.Where(h => !ids.Contains(h.RecordId)).ToArray());
    }

    private Task<bool> Update(GameProcessType game, Func<Hunt[], Hunt[]> change) => Queue(() =>
    {
        try
        {
            Save(game, change(Read(game)));
            WriteFailed = false;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            WriteFailed = true;
        }
        Changed?.Invoke(game);
        return !WriteFailed;
    });
}

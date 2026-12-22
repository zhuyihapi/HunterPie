using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Versions;
using HunterPie.Core.Domain.Interfaces;
using HunterPie.Core.Json;
using HunterPie.Core.Observability.Logging;
using HunterPie.Domain.Interfaces;
using HunterPie.Internal.Migrations;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace HunterPie.Internal.Initializers;

internal class ClientConfigMigrationInitializer : IInitializer
{
    private readonly ILogger _logger = LoggerFactory.Create();

    private static readonly Dictionary<int, ISettingsMigrator> _migrators = new()
    {
        { 0, new V2SettingsMigrator() },
        { 1, new V3SettingsMigrator() },
        { 2, new V4SettingsMigrator() },
        { 3, new V5SettingsMigrator() }
    };

    public Task Init()
    {
        InitializeFile(ConfigHelper.GetFullPath(ClientConfig.CONFIG_NAME));
        return Task.CompletedTask;
    }

    internal void InitializeFile(string configPath)
    {
        if (!File.Exists(configPath))
        {
            File.WriteAllText(configPath, JsonProvider.Serialize(new V5Config { Client = { EnableNativeModule = false } }));
            return;
        }

        string json = File.ReadAllText(configPath);
        var header = JsonConvert.DeserializeObject<VersionedConfig>(json);
        if (header == null)
        {
            _logger.Error("Unable to read the configuration version.");
            return;
        }

        if (!_migrators.TryGetValue(header.Version, out var first))
            return;

        var settings = (IVersionedConfig?)JsonConvert.DeserializeObject(json, first.GetRequiredType());
        if (settings == null)
            return;

        while (_migrators.TryGetValue(settings.Version, out var migrator))
        {
            if (!migrator.CanMigrate(settings))
                return;

            settings = migrator.Migrate(settings);
        }

        File.WriteAllText(configPath, JsonProvider.Serialize(settings));
    }
}

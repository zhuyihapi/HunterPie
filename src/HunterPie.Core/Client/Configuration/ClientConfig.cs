using HunterPie.Core.Architecture;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Converters;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Generics;
using HunterPie.Core.Domain.Mapper.Internal;
using HunterPie.Core.Settings;
using HunterPie.Core.Settings.Annotations;
using HunterPie.Core.Settings.Common;
using HunterPie.Core.Settings.Types;
using Newtonsoft.Json;
using System.Collections.ObjectModel;

namespace HunterPie.Core.Client.Configuration;

[Configuration(
    name: "CLIENT_STRING",
    icon: "ICON_HUNTERPIE",
    group: CommonConfigurationGroups.CLIENT)]
public class ClientConfig : ISettings
{

    #region General Settings
    [ConfigurationProperty("LANGUAGE_STRING", requiresRestart: true, group: CommonConfigurationGroups.GENERAL)]
    public GenericFileSelector Language { get; set; } = new GenericFileSelector("en-us.xml", "*.xml", ClientInfo.LanguagesPath);
    #endregion

    #region Customization Settings
    [ConfigurationProperty("MINIMIZE_TO_SYSTEM_TRAY_STRING", group: CommonConfigurationGroups.CUSTOMIZATIONS)]
    public Observable<bool> MinimizeToSystemTray { get; set; } = true;

    [ConfigurationProperty("SEAMLESS_STARTUP_STRING", group: CommonConfigurationGroups.CUSTOMIZATIONS)]
    public Observable<bool> EnableSeamlessStartup { get; set; } = false;

    [ConfigurationProperty("SEAMLESS_SHUTDOWN_STRING", group: CommonConfigurationGroups.CUSTOMIZATIONS)]
    public Observable<bool> EnableSeamlessShutdown { get; set; } = false;

    [ConfigurationProperty("SHUTDOWN_ON_GAME_EXIT", group: CommonConfigurationGroups.CUSTOMIZATIONS)]
    public Observable<bool> ShouldShutdownOnGameExit { get; set; } = false;
    #endregion

    #region Native Settings
    [ConfigurationProperty("ENABLE_NATIVE_MODULE_STRING", availableGames: GameProcessType.MonsterHunterWorld, group: CommonConfigurationGroups.NATIVE)]
    public Observable<bool> EnableNativeModule { get; set; } = true;
    #endregion

    #region Rendering Settings
    [ConfigurationProperty("RENDERING_STRATEGY_STRING", requiresRestart: true, group: CommonConfigurationGroups.RENDERING)]
    public Observable<RenderingStrategy> Render { get; set; } = RenderingStrategy.Hardware;

    [ConfigurationProperty("ENABLE_RENDERING_FPS_LIMIT", requiresRestart: true, group: CommonConfigurationGroups.RENDERING)]
    public Observable<bool> IsFramePerSecondLimitEnabled { get; set; } = false;

    [ConfigurationProperty("RENDERING_FPS_STRING", requiresRestart: true, group: CommonConfigurationGroups.RENDERING)]
    [ConfigurationConditional(nameof(IsFramePerSecondLimitEnabled), withValue: true)]
    public Range RenderFramePerSecond { get; set; } = new Range(60, 1000, 1, 1);
    #endregion

    #region Scanning Settings
    [ConfigurationProperty("POLLING_RATE_STRING", group: CommonConfigurationGroups.SCANNING)]
    public Range PollingRate { get; set; } = new(50, 1000, 1, 1);
    #endregion

    #region Development Settings
    [ConfigurationProperty("DEV_ENABLE_FEATURE_FLAG", requiresRestart: true, group: CommonConfigurationGroups.DEVELOPMENT)]
    public Observable<bool> EnableFeatureFlags { get; set; } = false;

    [ConfigurationProperty("DEV_PROFILE_ALLOCATIONS_ON_DEBUG_START", group: CommonConfigurationGroups.DEVELOPMENT)]
    public Observable<bool> ProfileAllocationsOnDebugStart { get; set; } = true;

    [ConfigurationProperty("DEV_TRACE_HUD_GAPS", group: CommonConfigurationGroups.DEVELOPMENT)]
    public Observable<bool> TraceHudGaps { get; set; } = false;
    #endregion

    // Keep both persisted keys compatible with existing profiles and their WPF bindings.
    public Observable<GameType> DefaultGameType { get; } = GameType.Wilds;
    public Observable<GameProcessType> LastConfiguredGame { get; } = GameProcessType.MonsterHunterWilds;

    public ClientConfig()
    {
        var toProcess = new GameTypeToGameProcessMapper();
        var toGame = new GameProcessToGameTypeMapper();
        // Observable suppresses unchanged values, so the reverse update stops immediately.
        DefaultGameType.PropertyChanged += (_, _) =>
        {
            var process = toProcess.Map(DefaultGameType.Value);
            if (process == GameProcessType.None)
                DefaultGameType.Value = GameType.Wilds;
            else
                LastConfiguredGame.Value = process;
        };
        LastConfiguredGame.PropertyChanged += (_, _) =>
        {
            var process = LastConfiguredGame.Value;
            if (process is GameProcessType.MonsterHunterRise or GameProcessType.MonsterHunterWorld or GameProcessType.MonsterHunterWilds)
                DefaultGameType.Value = toGame.Map(process)!.Value;
            else
                LastConfiguredGame.Value = toProcess.Map(DefaultGameType.Value);
        };
    }

    // Themes
    [JsonConverter(typeof(ObservableCollectionConverter<string>))]
    public ObservableCollection<string> Themes { get; set; } = new();
}

using HunterPie.Core.Architecture;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Converters;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Generics;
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
    // Preserve existing configuration values without exposing unavailable online settings.
    public Observable<bool> EnableAutoUpdate { get; set; } = false;
    public Observable<bool> EnableAutoUpdateConfirmation { get; set; } = true;
    public Secret SupporterSecretToken { get; set; } = new();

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
    #endregion

    public Observable<GameType> DefaultGameType { get; set; } = GameType.Rise;

    // States
    public Observable<GameProcessType> LastConfiguredGame { get; set; } = GameProcessType.MonsterHunterRise;

    // Themes
    [JsonConverter(typeof(ObservableCollectionConverter<string>))]
    public ObservableCollection<string> Themes { get; set; } = new();
}
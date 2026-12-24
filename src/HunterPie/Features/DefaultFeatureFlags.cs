using HunterPie.Core.Domain.Constants;
using HunterPie.Core.Domain.Features.Domain;
using HunterPie.Internal.Logger;
using Newtonsoft.Json;
using System.Collections.Generic;

namespace HunterPie.Features;

[JsonObject(MemberSerialization.OptIn)]
internal class DefaultFeatureFlags
{
    internal readonly Dictionary<string, IFeature> Flags = new()
    {
        { FeatureFlags.FEATURE_NATIVE_LOGGER, new NativeLoggerFeature() },
        { FeatureFlags.FEATURE_METRICS_WIDGET, new Feature() },
        { FeatureFlags.FEATURE_ADVANCED_DEV, new Feature() },
    };

    // Populate existing instances so bindings survive reloads and unknown keys stay ignored.
    [JsonProperty(FeatureFlags.FEATURE_NATIVE_LOGGER)]
    private IFeature NativeLogger => Flags[FeatureFlags.FEATURE_NATIVE_LOGGER];

    [JsonProperty(FeatureFlags.FEATURE_METRICS_WIDGET)]
    private IFeature Metrics => Flags[FeatureFlags.FEATURE_METRICS_WIDGET];

    [JsonProperty(FeatureFlags.FEATURE_ADVANCED_DEV)]
    private IFeature Advanced => Flags[FeatureFlags.FEATURE_ADVANCED_DEV];

    public IReadOnlyDictionary<string, IFeature> ReadOnlyFlags => Flags;
}

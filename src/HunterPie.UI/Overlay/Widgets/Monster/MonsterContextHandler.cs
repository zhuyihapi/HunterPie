using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Integrations.Datasources.Common.Entity.Enemy;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Events;
using HunterPie.Core.Game.Services.Monster;
using HunterPie.Core.Game.Services.Monster.Events;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using HunterPie.UI.Overlay.Widgets.Monster.Adapters;
using HunterPie.UI.Overlay.Widgets.Monster.ViewModels;
using System;
using System.ComponentModel;
using System.Linq;

namespace HunterPie.UI.Overlay.Widgets.Monster;

public class MonsterContextHandler : BossMonsterViewModel, IContextHandler, IDisposable
{
    private readonly IGame _game;
    private readonly ITargetDetectionService _targetDetectionService;
    public readonly IMonster Context;
    private readonly MonsterLifetime _lifetime;
    private volatile bool _disposed;
    internal HealthFeed Samples { get; } = Diagnostics.HudTiming.Enabled ? new() : null;
    internal event Action SelectionChanged;
    internal Target LastTarget { get; set; }
    internal override WildsEntity TraceEntity => (Context as MHWildsMonster)?.TraceEntity;

    internal void TraceBinding() =>
        WildsTrace.Current?.Observe(TraceEntity, WildsStep.Binding, IsAlive ? WildsReason.Alive : WildsReason.NotAlive);

    public MonsterContextHandler(
        IGame game,
        IMonster context,
        ITargetDetectionService targetDetectionService,
        MonsterWidgetConfig config
    ) : base(config)
    {
        _game = game;
        _targetDetectionService = targetDetectionService;
        Context = context;
        _lifetime = MonsterLifetime.For(context);
        try
        {
            HookEvents();
            AddEnrage();
            UpdateData();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void HookEvents()
    {
        _targetDetectionService.OnTargetChanged += OnTargetDetectionChanged;
        Config.TargetMode.PropertyChanged += OnTargetModeChange;
        Config.IsTargetingEnabled.PropertyChanged += OnTargetModeChange;
        Context.OnHealthChange += OnHealthUpdate;
        Context.OnStaminaChange += OnStaminaUpdate;
        Context.OnCaptureThresholdChange += OnCaptureThresholdChange;
        Context.OnEnrageStateChange += OnEnrageStateChange;
        Context.OnSpawn += OnSpawn;
        Context.OnDeath += OnDespawn;
        Context.OnCapture += OnDespawn;
        Context.OnDespawn += OnDespawn;
        Context.OnTargetChange += OnTargetChange;
        Context.OnNewPartFound += OnNewPartFound;
        Context.OnNewAilmentFound += OnNewAilmentFound;
        Context.OnCrownChange += OnCrownChange;
        Context.OnWeaknessesChange += OnWeaknessesChange;
    }

    public void UnhookEvents()
    {
        _targetDetectionService.OnTargetChanged -= OnTargetDetectionChanged;
        Config.TargetMode.PropertyChanged -= OnTargetModeChange;
        Config.IsTargetingEnabled.PropertyChanged -= OnTargetModeChange;
        Context.OnHealthChange -= OnHealthUpdate;
        Context.OnStaminaChange -= OnStaminaUpdate;
        Context.OnCaptureThresholdChange -= OnCaptureThresholdChange;
        Context.OnEnrageStateChange -= OnEnrageStateChange;
        Context.OnSpawn -= OnSpawn;
        Context.OnDeath -= OnDespawn;
        Context.OnCapture -= OnDespawn;
        Context.OnDespawn -= OnDespawn;
        Context.OnTargetChange -= OnTargetChange;
        Context.OnNewPartFound -= OnNewPartFound;
        Context.OnNewAilmentFound -= OnNewAilmentFound;
        Context.OnCrownChange -= OnCrownChange;
        Context.OnWeaknessesChange -= OnWeaknessesChange;
    }

    private void OnTargetDetectionChanged(object sender, InferTargetChangedEventArgs e) =>
        HandleTargetUpdate(
            lockOnTarget: Context.Target,
            manualTarget: Context.ManualTarget,
            inferredTarget: _targetDetectionService.Infer(Context)
        );

    private void OnTargetModeChange(object sender, PropertyChangedEventArgs _) =>
        HandleTargetUpdate(
            lockOnTarget: Context.Target,
            manualTarget: Context.ManualTarget,
            inferredTarget: _targetDetectionService.Infer(Context)
        );

    private void OnSpawn(object sender, EventArgs e)
    {
        if (_disposed || _lifetime.IsTerminal)
            return;
        IsQurio = Context is MHRMonster { MonsterType: MonsterType.Qurio };
        Name = Context.Name;

        Em = BuildMonsterEmByContext();

        UpdateEligibility();

        FetchMonsterIcon();

        UIThread.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            if (Types.Count > 0)
                return;

            foreach (string typeId in Context.Types)
                Types.Add(typeId);
        });
    }

    private void OnDespawn(object sender, EventArgs e)
    {
        _lifetime.End();
        UpdateEligibility();
    }

    private void UpdateEligibility()
    {
        bool alive = !_lifetime.IsTerminal && Context.Health > 0;
        if (_disposed)
            return;

        bool previous = IsAlive;
        IsAlive = alive;
        // Capture can arrive during the HP getter or between the check and
        // publication. A later terminal callback will itself clear IsAlive.
        if (alive && _lifetime.IsTerminal)
            IsAlive = false;
        if (previous == IsAlive)
            return;
        SelectionChanged?.Invoke();
        TraceBinding();
    }

    private void OnCaptureThresholdChange(object sender, IMonster e)
    {
        CaptureThreshold = e.CaptureThreshold;
        IsCapturable = CaptureThreshold >= (Health / MaxHealth);
        CanBeCaptured = e.CaptureThreshold > 0;
    }
    private void OnWeaknessesChange(object sender, Element[] e)
    {
        UIThread.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            lock (Weaknesses)
            {
                Weaknesses.Clear();

                foreach (Element weakness in e)
                    Weaknesses.Add(weakness);
            }
        });
    }

    private void OnStaminaUpdate(object sender, EventArgs e)
    {
        MaxStamina = Context.MaxStamina;
        Stamina = Context.Stamina;
    }

    private void OnEnrageStateChange(object sender, EventArgs e) => IsEnraged = Context.IsEnraged;

    private void OnCrownChange(object sender, EventArgs e) => Crown = Context.Crown;

    private void OnNewAilmentFound(object sender, IMonsterAilment e)
    {
        UIThread.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            bool contains = Ailments.ToArray()
                        .Cast<MonsterAilmentContextHandler>()
                        .Any(p => p.Context == e);

            if (contains)
                return;

            Ailments.Add(new MonsterAilmentContextHandler(Context, e, Config));
        });
    }

    private void OnNewPartFound(object sender, IMonsterPart e)
    {
        UIThread.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            bool contains = Parts.ToArray()
                        .Cast<MonsterPartContextHandler>()
                        .Any(p => p.Context == e);

            if (contains)
                return;

            Parts.Add(new MonsterPartContextHandler(Context, e, Config));
        });
    }

    private void OnTargetChange(object sender, MonsterTargetEventArgs e)
    {
        if (_disposed)
            return;
        HandleTargetUpdate(
            lockOnTarget: e.LockOnTarget,
            manualTarget: e.ManualTarget,
            inferredTarget: _targetDetectionService.Infer(Context)
        );
        SelectionChanged?.Invoke();
    }

    private void PublishHealth()
    {
        double max = Context.MaxHealth;
        double current = Context.Health;
        Samples?.Publish(new(current, max, System.Diagnostics.Stopwatch.GetTimestamp(), _game.Player?.StageId ?? -1));
        MaxHealth = max;
        Health = current;
    }

    private void OnHealthUpdate(object sender, EventArgs e)
    {
        if (_disposed || _lifetime.IsTerminal)
            return;
        PublishHealth();
        UpdateEligibility();
        IsCapturable = CaptureThreshold >= (Health / MaxHealth);
    }

    private void UpdateData()
    {
        IsQurio = Context is MHRMonster { MonsterType: MonsterType.Qurio };
        Variant = Context.Variant;

        if (Context.Id > -1)
        {
            Name = Context.Name;
            Em = BuildMonsterEmByContext();

            FetchMonsterIcon();
        }

        PublishHealth();

        HandleTargetUpdate(
            lockOnTarget: Context.Target,
            manualTarget: Context.ManualTarget,
            inferredTarget: _targetDetectionService.Infer(Context)
        );
        MaxStamina = Context.MaxStamina;
        Stamina = Context.Stamina;
        TargetType = Context.Target;
        Crown = Context.Crown;
        IsEnraged = Context.IsEnraged;
        UpdateEligibility();
        TraceBinding();
        CaptureThreshold = Context.CaptureThreshold;
        CanBeCaptured = Context.CaptureThreshold > 0;
        IsCapturable = CaptureThreshold >= (Health / MaxHealth);

        UIThread.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            foreach (string typeId in Context.Types)
                Types.Add(typeId);

            foreach (Element weakness in Context.Weaknesses)
                Weaknesses.Add(weakness);

            if (Parts.Count != Context.Parts.Count || Ailments.Count != Context.Ailments.Count)
            {
                foreach (IMonsterPart part in Context.Parts)
                {
                    bool contains = Parts
                        .ToArray()
                        .Cast<MonsterPartContextHandler>()
                        .Any(p => p.Context == part);

                    if (contains)
                        continue;

                    Parts.Add(new MonsterPartContextHandler(Context, part, Config));
                }

                foreach (IMonsterAilment ailment in Context.Ailments)
                {
                    bool contains = Ailments
                        .ToArray()
                        .Cast<MonsterAilmentContextHandler>()
                        .Any(p => p.Context == ailment);

                    if (contains)
                        continue;

                    Ailments.Add(new MonsterAilmentContextHandler(Context, ailment, Config));
                }
            }
        });
    }

    private void AddEnrage() => UIThread.BeginInvoke(() =>
    {
        if (!_disposed)
            Ailments.Add(new MonsterAilmentContextHandler(Context, Context.Enrage, Config));
    });

    private string BuildMonsterEmByContext()
    {
        return Context switch
        {
            MHRMonster ctx => $"Rise_{ctx.Id:00}",
            MHWMonster ctx => $"World_{ctx.Id:00}",
            MHWildsMonster ctx => $"Wilds_{ctx.Id:00}",
            _ => throw new NotImplementedException("unreachable")
        };
    }

    private void HandleTargetUpdate(
        Target lockOnTarget,
        Target manualTarget,
        Target inferredTarget
    )
    {
        TargetType = MonsterTargetAdapter.Adapt(Config, lockOnTarget, manualTarget, inferredTarget);
        LastTarget = TargetType;
        IsTarget = TargetType == Target.Self || (TargetType == Target.None && !Config.ShowOnlyTarget);
    }

    public void Dispose()
    {
        _disposed = true;
        Samples?.Close();
        SelectionChanged = null;
        UnhookEvents();

        foreach (MonsterPartViewModel part in Parts)
            part.Dispose();

        foreach (MonsterAilmentViewModel ailment in Ailments)
            ailment.Dispose();

        Parts.Clear();
        Ailments.Clear();
    }
}
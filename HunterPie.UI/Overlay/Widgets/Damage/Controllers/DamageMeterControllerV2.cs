using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Extensions;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Events;
using HunterPie.Core.List;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Utils;
using HunterPie.UI.Architecture.Brushes;
using HunterPie.UI.Architecture.Colors;
using HunterPie.UI.Overlay.ViewModels;
using HunterPie.UI.Overlay.Widgets.Damage.Helpers;
using HunterPie.UI.Overlay.Widgets.Damage.ViewModels;
using LiveCharts.Wpf;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ObservableColor = HunterPie.Core.Settings.Types.Color;


namespace HunterPie.UI.Overlay.Widgets.Damage.Controllers;

#nullable enable
public class DamageMeterControllerV2 : IContextHandler
{
    private readonly ILogger _logger = LoggerFactory.Create();

    private readonly IContext _context;
    private readonly WidgetContext _widgetContext;
    private MeterViewModelV2 _viewModel;
    private MeterViewModelV2 _viewModelSnapshot;
    private readonly DamageMeterWidgetConfig _config;

    private readonly ConcurrentDictionary<IPartyMember, PartyMemberContext> _members = new();
    private readonly ConcurrentDictionary<IPartyMember, PetViewModel> _pets = new();
    private IQuest? _observedQuest;
    private int _windowSecondsCount;

    public DamageMeterControllerV2(
        IContext context,
        MeterViewModelV2 viewModel,
        WidgetContext widgetContext,
        DamageMeterWidgetConfig config)
    {
        _context = context;
        _config = config;
        _viewModel = viewModel;
        _viewModelSnapshot = viewModel;
        _widgetContext = widgetContext;

        HookEvents();
        UpdateData();
    }

    private void UpdateData()
    {
        _viewModel.InHuntingZone = _context.Game.Player.InHuntingZone || _context.Game.Quest is not null;
        _viewModel.MaxDeaths = _context.Game.Quest?.MaxDeaths ?? 0;
        _viewModel.Deaths = _context.Game.Quest?.Deaths ?? 0;
        _viewModel.TimeElapsed = _context.Game.TimeElapsed;

        foreach (IPartyMember member in _context.Game.Player.Party.Members)
            HandleMemberJoin(member);

        _viewModel.HasPetsToBeDisplayed = _pets.Keys.Count > 0;
    }

    public void HookEvents()
    {
        _context.Game.Player.Party.OnMemberJoin += OnMemberJoin;
        _context.Game.Player.Party.OnMemberLeave += OnMemberLeave;
        _context.Game.Player.OnVillageEnter += OnVillageStateUpdate;
        _context.Game.Player.OnVillageLeave += OnVillageStateUpdate;
        _context.Game.Player.OnStageUpdate += OnStageUpdate;
        _context.Game.OnTimeElapsedChange += OnTimeElapsedChange;
        _context.Game.OnQuestStart += OnQuestStart;
        _context.Game.OnQuestEnd += OnQuestEnd;
        _config.PlotSamplingInSeconds.PropertyChanged += OnPlotSlidingWindowChange;
        _config.ShowOnlySelf.PropertyChanged += OnShowOnlySelfChange;

        ObserveQuest(_context.Game.Quest);
    }

    public void UnhookEvents()
    {
        _context.Game.Player.Party.OnMemberJoin -= OnMemberJoin;
        _context.Game.Player.Party.OnMemberLeave -= OnMemberLeave;
        _context.Game.Player.OnVillageEnter -= OnVillageStateUpdate;
        _context.Game.Player.OnVillageLeave -= OnVillageStateUpdate;
        _context.Game.Player.OnStageUpdate -= OnStageUpdate;
        _context.Game.OnTimeElapsedChange -= OnTimeElapsedChange;
        _context.Game.OnQuestStart -= OnQuestStart;
        _context.Game.OnQuestEnd -= OnQuestEnd;
        _config.PlotSamplingInSeconds.PropertyChanged -= OnPlotSlidingWindowChange;
        _config.ShowOnlySelf.PropertyChanged -= OnShowOnlySelfChange;

        foreach (IPartyMember member in _members.Keys)
            HandleMemberLeave(member);

        ObserveQuest(null);
    }

    private void ObserveQuest(IQuest? quest)
    {
        if (_observedQuest != null)
            _observedQuest.OnDeathCounterChange -= OnDeathCounterChange;
        _observedQuest = quest;
        if (quest != null)
            quest.OnDeathCounterChange += OnDeathCounterChange;
    }

    private void OnShowOnlySelfChange(object? sender, PropertyChangedEventArgs e) => _viewModel.UIThread.BeginInvoke(
        () =>
        {
            bool shouldHideOthers = _config.ShowOnlySelf.Value;
            _members.Values.ForEach(it =>
            {
                it.ViewModel.IsVisible = it.ViewModel.IsUser || !shouldHideOthers;
                it.Plot.Series.Visibility = it.ViewModel.IsVisible
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            });
        });

    private void OnPlotSlidingWindowChange(object? sender, PropertyChangedEventArgs e)
    {
        _members.Values.ForEach(it => it.DamageHistory.AdjustSize((int)_config.PlotSamplingInSeconds.Current));
    }

    private void OnDeathCounterChange(object? sender, CounterChangeEventArgs e)
    {
        _viewModel.MaxDeaths = e.Max;
        _viewModel.Deaths = e.Current;
    }

    private void OnQuestEnd(object? sender, QuestEndEventArgs e)
    {
        _viewModel.UIThread.BeginInvoke(() =>
        {
            ObserveQuest(null);
            ClearMembers();
            _pets.Clear();

            _viewModel.TimeElapsed = e.TimeElapsed.TotalSeconds;
            _viewModelSnapshot = _viewModel;
            _widgetContext.ViewModel = _viewModelSnapshot;

            _viewModel = new MeterViewModelV2(_config);
        });
    }

    private void OnQuestStart(object? sender, IQuest e)
    {
        _viewModel.UIThread.BeginInvoke(() =>
        {
            _widgetContext.ViewModel = _viewModel;

            _pets.Clear();
            ClearMembers();
            _viewModel.Players.Clear();
            _viewModel.Pets.Members.Clear();
            _logger.CatchAndLog(_viewModel.Series.Clear);

            foreach (IPartyMember member in _context.Game.Player.Party.Members)
                HandleMemberJoin(member);

            ObserveQuest(e);
            _viewModel.MaxDeaths = e.MaxDeaths;
            _viewModel.Deaths = e.Deaths;

            _viewModel.InHuntingZone = true;
        });
    }

    private void OnStageUpdate(object? sender, EventArgs e)
    {
        if (_context.Game.Quest is not null)
            return;

        _viewModel.UIThread.BeginInvoke(() =>
        {
            _widgetContext.ViewModel = _viewModel;

            ClearMembers();
            _viewModel.Players.Clear();
            _viewModel.Pets.Members.Clear();
            _logger.CatchAndLog(_viewModel.Series.Clear);

            foreach (IPartyMember member in _context.Game.Player.Party.Members)
                HandleMemberJoin(member);

            _viewModel.MaxDeaths = 0;

            _viewModel.InHuntingZone = _context.Game.Player.InHuntingZone;
        });
    }


    private void OnVillageStateUpdate(object? sender, EventArgs e)
    {
        bool isVisibleArea = _context.Game.Player.InHuntingZone || _context.Game.Quest is not null;
        _viewModelSnapshot.InHuntingZone = isVisibleArea;
        _viewModel.InHuntingZone = isVisibleArea;
    }

    private void OnTimeElapsedChange(object? sender, TimeElapsedChangeEventArgs e)
    {
        const double precision = 0.5;
        double lastUpdate = _viewModel.TimeElapsed % precision;
        double newUpdate = e.TimeElapsed % precision;

        _viewModel.TimeElapsed = e.TimeElapsed;

        bool canUpdate = newUpdate < lastUpdate;

        if (!canUpdate)
            return;

        _viewModel.UIThread.BeginInvoke(() =>
        {
            CalculatePlayerSeries();
            CalculatePetsDamage();
            _viewModel.SortMembers();
        });
    }

    private void OnMemberLeave(object? sender, IPartyMember e) =>
        _viewModel.UIThread.BeginInvoke(() => HandleMemberLeave(e));

    private void OnMemberJoin(object? sender, IPartyMember e) =>
        _viewModel.UIThread.BeginInvoke(() => HandleMemberJoin(e));

    private void OnWeaponChange(object? sender, IPartyMember e)
    {
        if (!_members.TryGetValue(e, out PartyMemberContext? memberCtx))
            return;

        memberCtx.ViewModel.Weapon = e.Weapon;
    }

    private void OnDamageDealt(object? sender, IPartyMember e)
    {
        if (e.Damage <= 0)
            return;

        if (!_members.TryGetValue(e, out PartyMemberContext? memberCtx))
            return;

        if (memberCtx.ViewModel.Damage <= 0)
            memberCtx.FirstHitAt = _context.Game.TimeElapsed;

        memberCtx.ViewModel.Damage = e.Damage;
    }

    private void AddPet(IPartyMember pet)
    {
        if (_pets.ContainsKey(pet))
            return;

        ObservableColor color = PlayerConfigHelper.GetColorFromPlayer(
            game: _context.Process.Type,
            slot: Math.Max(pet.Slot - 5, 0),
            isSelf: pet.IsMyself
        );
        var petViewModel = new PetViewModel(
            damageBar: new DamageBarViewModel(color)
        )
        {
            Name = pet.Name,
        };

        if (!_pets.TryAdd(pet, petViewModel))
            return;

        _viewModel.Pets.Members.Add(petViewModel);

        _viewModel.HasPetsToBeDisplayed = !_pets.IsEmpty;

        _logger.Debug($"added pet {pet.Name}");
    }

    private void RemovePet(IPartyMember pet)
    {
        if (!_pets.ContainsKey(pet))
            return;

        _pets.Remove(pet, out _);
        _viewModel.HasPetsToBeDisplayed = !_pets.IsEmpty;

        _logger.Debug($"removed pet {pet.Name}");
    }

    private void AddMember(IPartyMember member)
    {
        if (_members.ContainsKey(member))
            return;

        bool isPlayer = member.Type == MemberType.Player;

        ObservableColor playerColor = PlayerConfigHelper.GetColorFromPlayer(
            game: _context.Process.Type,
            slot: isPlayer ? member.Slot : null,
            isSelf: member.IsMyself
        );
        bool isVisible = !_config.ShowOnlySelf || member.IsMyself;
        var line = BuildPlayerPlots(member.Name, playerColor);
        var memberContext = new PartyMemberContext
        {
            ViewModel = new PlayerViewModel(_config)
            {
                Name = member.Name,
                Damage = member.Damage,
                Weapon = member.Weapon,
                Bar = new DamageBarViewModel(playerColor),
                IsUser = member.IsMyself,
                MasterRank = member.MasterRank,
                IsVisible = isVisible,
                Affinity = isPlayer ? member.Status?.Affinity : null,
                RawDamage = isPlayer ? member.Status?.RawDamage : null,
                ElementalDamage = isPlayer ? member.Status?.ElementalDamage : null,
            },
            Plot = new DamagePlot(line),
            Status = isPlayer ? member.Status : null,
            JoinedAt = _context.Game.TimeElapsed,
            FirstHitAt = member.Damage > 0
                ? _context.Game.TimeElapsed
                : -1,
            DamageHistory = new SlidingWindow<int>((int)_config.PlotSamplingInSeconds.Current),
        };

        if (!_members.TryAdd(member, memberContext))
            return;

        _viewModel.Series.Add(line);
        if (!isVisible)
            line.Visibility = Visibility.Collapsed;
        _viewModel.Players.Add(memberContext.ViewModel);

        member.OnDamageDealt += OnDamageDealt;
        member.OnWeaponChange += OnWeaponChange;
        if (memberContext.Status is { } status)
        {
            status.AffinityChanged += memberContext.OnAffinityChanged;
            status.RawDamageChanged += memberContext.OnRawDamageChanged;
            status.ElementalDamageChanged += memberContext.OnElementalDamageChanged;
        }

        _logger.Debug($"added player {member.Name} | {memberContext.JoinedAt} to party [{member.GetHashCode():X08}]");
    }

    private void ClearMembers()
    {
        foreach (var (member, context) in _members)
            DetachMember(member, context);
        _members.Clear();
        _windowSecondsCount = 0;
    }

    private void DetachMember(IPartyMember member, PartyMemberContext memberCtx)
    {
        member.OnDamageDealt -= OnDamageDealt;
        member.OnWeaponChange -= OnWeaponChange;
        if (memberCtx.Status is { } status)
        {
            status.AffinityChanged -= memberCtx.OnAffinityChanged;
            status.RawDamageChanged -= memberCtx.OnRawDamageChanged;
            status.ElementalDamageChanged -= memberCtx.OnElementalDamageChanged;
        }
    }

    private void RemoveMember(IPartyMember member)
    {
        if (!_members.TryRemove(member, out PartyMemberContext? memberCtx))
            return;

        DetachMember(member, memberCtx);
        if (_viewModel.Players.Contains(memberCtx.ViewModel))
            _viewModel.Players.Remove(memberCtx.ViewModel);

        if (_viewModel.Series.Contains(memberCtx.Plot.Series))
            _logger.CatchAndLog(() => _viewModel.Series.Remove(memberCtx.Plot.Series));

        _logger.Debug($"removed player {member.Name} from party [{member.GetHashCode():X08}]");
    }

    private void HandleMemberJoin(IPartyMember member)
    {
        Action<IPartyMember>? handler = member.Type switch
        {
            MemberType.Pet => AddPet,
            MemberType.Player or
            MemberType.Companion => AddMember,
            _ => null
        };

        handler?.Invoke(member);
    }

    private void HandleMemberLeave(IPartyMember member)
    {
        Action<IPartyMember>? handler = member.Type switch
        {
            MemberType.Pet => RemovePet,
            MemberType.Player or
            MemberType.Companion => RemoveMember,
            _ => null
        };

        handler?.Invoke(member);
    }

    private void CalculatePlayerSeries()
    {
        double totalDamage = _members.Keys.Sum(it => (double)it.Damage);
        bool shouldDiscardOldPlots = _config.IsOldPlotDiscardingEnabled;
        double plottingWindowSize = _config.PlotSlidingWindowInSeconds.Current;
        double plotSampleRate = _config.PlotSamplingInSeconds.Current;
        int secondsCount = (int)Math.Floor(_viewModel.TimeElapsed % plotSampleRate);
        bool hasBeenOneSecond = secondsCount != _windowSecondsCount;
        _windowSecondsCount = secondsCount;

        double maxAxisY = 5;
        foreach ((IPartyMember member, PartyMemberContext memberCtx) in _members)
        {
            memberCtx.ViewModel.Bar.Percentage = totalDamage > 0
                ? member.Damage / totalDamage * 100
                : 0;

            if (hasBeenOneSecond)
                memberCtx.DamageHistory.Add(memberCtx.ViewModel.Damage);

            double newDps = CalculateDpsByConfiguredStrategy(memberCtx);
            memberCtx.ViewModel.IsIncreasing = newDps > memberCtx.ViewModel.DPS;
            memberCtx.ViewModel.DPS = newDps;

            Point point = CalculatePointByConfiguredStrategy(memberCtx, plotSampleRate);
            memberCtx.Plot.Append(point, shouldDiscardOldPlots ? plottingWindowSize : double.PositiveInfinity);
            maxAxisY = Math.Max(maxAxisY, memberCtx.Plot.Maximum);
        }

        _viewModel.MaxPlotValue = maxAxisY;
    }

    private void CalculatePetsDamage()
    {
        double totalDamage = _pets.Keys.Sum(pet => pet.Damage);
        _viewModel.Pets.TotalDamage = (int)totalDamage;

        foreach ((IPartyMember pet, PetViewModel viewModel) in _pets)
            viewModel.DamageBar.Percentage = pet.Damage / totalDamage * 100;
    }

    private double CalculateDpsByConfiguredStrategy(PartyMemberContext memberContext)
    {
        double timeElapsed = _config.DpsCalculationStrategy.Value switch
        {
            DPSCalculationStrategy.RelativeToQuest => _viewModel.TimeElapsed,
            DPSCalculationStrategy.RelativeToJoin => _viewModel.TimeElapsed - Math.Min(_viewModel.TimeElapsed, memberContext.JoinedAt),
            DPSCalculationStrategy.RelativeToFirstHit => _viewModel.TimeElapsed - Math.Min(_viewModel.TimeElapsed, memberContext.FirstHitAt),
            _ => 1,
        };
        timeElapsed = Math.Max(1, timeElapsed);

        return memberContext.ViewModel.Damage / timeElapsed;
    }

    private Point CalculatePointByConfiguredStrategy(PartyMemberContext context, double plotSampleSize)
    {
        double GetSlidingWindow()
        {
            int previousDamage = context.DamageHistory.GetFirst() ?? 0;
            return (context.ViewModel.Damage - previousDamage) / plotSampleSize;
        }

        double damage = _config.DamagePlotStrategy.Value switch
        {
            DamagePlotStrategy.TotalDamage => context.ViewModel.Damage,
            DamagePlotStrategy.DamagePerSecond => context.ViewModel.DPS,
            DamagePlotStrategy.MovingAverageDamagePerSecond => GetSlidingWindow(),
            _ => throw new NotImplementedException(),
        };

        return new Point(_viewModel.TimeElapsed, damage);
    }

    private static LineSeries BuildPlayerPlots(string name, string color)
    {
        var actualColor = (Color)ColorConverter.ConvertFromString(color);
        return new LineSeries
        {
            Title = name,
            Stroke = new SolidColorBrush(actualColor),
            Fill = ColorFadeGradient.FromColor(
                color: AnalogousColor.NegativeFrom(
                    main: actualColor,
                    angle: 41.5
                )
            ),
            PointGeometry = null,
            StrokeThickness = 1,
            LineSmoothness = 0,
        };
    }
}

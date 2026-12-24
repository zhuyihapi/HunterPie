using HunterPie.Core.Address.Map;
using HunterPie.Core.Architecture.Events;
using HunterPie.Core.Client.Localization;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Process.Entity;
using HunterPie.Core.Extensions;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Entity.Game.Chat;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.Game.Events;
using HunterPie.Core.Game.Services;
using HunterPie.Core.Observability.Logging;
using HunterPie.Core.Scan.Service;
using HunterPie.Core.Utils;
using HunterPie.Integrations.Datasources.Common.Entity.Game;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Crypto;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Monster;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.Quest;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Definitions.World;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Crypto;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game.Moon;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game.Quest;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game.Quest.Data;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Player;
using HunterPie.Integrations.Datasources.MonsterHunterWilds.Utils;
using System.Diagnostics;

namespace HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;

public sealed class MHWildsGame : CommonGame
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly Stopwatch _stopwatch = new();

    private readonly MHWildsCryptoService _cryptoService;
    private readonly ILocalizationRepository _localizationRepository;
    private readonly MHWildsMonsterTargetKeyManager _monsterTargetKeyManager;

    private readonly MHWildsPlayer _player;
    public override IPlayer Player => _player;

    public override IAbnormalityCategorizationService AbnormalityCategorizationService => throw new NotImplementedException();

    private readonly MonsterDiscoveryScheduler _discovery;
    private readonly MonsterDiscoveryBatch<MHWildsMonster> _batch;
    private MonsterCandidateCache _candidates = new();
    private int _resetCandidates;
    private volatile WildsStage _stage = new(-1);
    internal WildsStage TraceStage => _stage;
    private readonly Dictionary<nint, MHWildsMonster> _monsters = new(3);
    public override IReadOnlyCollection<IMonster> Monsters { get; }

    public override IChat? Chat => null;

    private bool _isHudOpen;

    public override bool IsHudOpen
    {
        get => _isHudOpen;
        protected set
        {
            if (_isHudOpen == value)
                return;

            _isHudOpen = value;
            this.Dispatch(
                toDispatch: _onHudStateChange,
                data: this
            );
        }
    }

    private float _timeElapsed;
    public override float TimeElapsed
    {
        get => _timeElapsed;
        protected set
        {
            if (_timeElapsed.Equals(value))
                return;

            bool hasReset = Math.Abs(value - _timeElapsed) > 5;

            _timeElapsed = value;
            this.Dispatch(
                toDispatch: _onTimeElapsedChange,
                data: new TimeElapsedChangeEventArgs(hasReset, value)
            );
        }
    }

    private MHWildsQuest? _quest;
    public override IQuest? Quest => _quest;

    public MoonPhase Moon
    {
        get;
        private set
        {
            if (value == field)
                return;

            MoonPhase lastPhase = field;
            field = value;

            this.Dispatch(
                toDispatch: _moonChanged,
                data: new SimpleValueChangeEventArgs<MoonPhase>(lastPhase, value)
            );
        }
    }

    private readonly SmartEvent<SimpleValueChangeEventArgs<MoonPhase>> _moonChanged = new();
    public event EventHandler<SimpleValueChangeEventArgs<MoonPhase>> MoonChanged
    {
        add => _moonChanged.Hook(value);
        remove => _moonChanged.Unhook(value);
    }

    public MHWildsGame(
        IGameProcess process,
        IScanService scanService,
        ILocalizationRepository localizationRepository,
        MHWildsMonsterTargetKeyManager monsterTargetKeyManager) : base(process, scanService)
    {
        Monsters = _monsters.Values;
        _localizationRepository = localizationRepository;
        _monsterTargetKeyManager = monsterTargetKeyManager;
        _cryptoService = new MHWildsCryptoService(process.Memory);
        _player = new MHWildsPlayer(
            process: process,
            scanService: scanService,
            monsterTargetKeyManager: _monsterTargetKeyManager,
            cryptoService: _cryptoService,
            localizationRepository: _localizationRepository
        );
        _batch = new(_monsters, static monster => monster.BasicData, HandleMonsterDespawn, HandleMonsterSpawn, HandleMonsterRetained);
        AsyncDelegate discover = GetMonstersAsync;
        _discovery = new MonsterDiscoveryScheduler(
            () => RunMeasuredAsync(discover, nameof(MHWildsGame) + "." + nameof(GetMonstersAsync)),
            _batch.Publish, TimeProvider.System);
        _player.OnStageUpdate += (_, _) =>
        {
            _stage = new WildsStage(_player.StageId);
            Interlocked.Exchange(ref _resetCandidates, 1);
            _discovery.Invalidate();
            WildsTrace.Current?.Enter(_stage);
            _stopwatch.Restart();
            _timeElapsed = 0;
            _monsterTargetKeyManager.ClearMonsters();
        };
    }

    [ScannableMethod]
    internal async Task GetHUDStateAsync()
    {
        byte state = await Memory.DerefAsync<byte>(
            address: AddressMap.GetAbsolute("Game::GUIManager"),
            offsets: AddressMap.GetOffsets("GUI::IsNPCIndicatorVisible")
        );

        IsHudOpen = state != 2;
    }

    [ScannableMethod]
    private Task ApplyMonsterDiscoveryAsync()
    {
        _discovery?.Poll();
        return Task.CompletedTask;
    }

    private async Task GetMonstersAsync()
    {
        WildsStage stage = _stage;
        if (Interlocked.Exchange(ref _resetCandidates, 0) != 0)
        {
            _candidates = new MonsterCandidateCache();
            _batch.BeginStage();
        }

        nint monsterArrayPointer = await Memory.ReadAsync(
            address: AddressMap.GetAbsolute("Game::EnemyManager"),
            offsets: AddressMap.GetOffsets("Environment::MonsterList")
        );
        if (_discovery.ShouldStop)
            return;

        nint[]? monsters = await MonsterListSnapshot.ReadAsync(Memory, monsterArrayPointer, stage);
        _batch.Begin(monsters, stage);
        if (monsters == null || _discovery.ShouldStop)
            return;

        _candidates.BeginPass(monsterArrayPointer, Environment.TickCount64);
        foreach (nint address in monsters)
        {
            if (_discovery.ShouldStop)
                return;

            if (address.IsNullPointer())
            {
                WildsTrace.Current?.Candidate(stage, address, WildsReason.NullEntry);
                continue;
            }
            if (!_batch.NeedsIdentity(address) || !_candidates.ShouldCheck(address))
                continue;

            // Most candidates are not monsters. Reject them before requesting basic data.
            int magic = (int)await Memory.ReadPtrAsync(
                address: address,
                offsets: AddressMap.GetOffsets("Monster::Magic")
            );
            if (_discovery.ShouldStop)
                return;

            if (magic != 0x6D0045)
            {
                WildsTrace.Current?.Candidate(stage, address,
                    magic == 0 ? WildsReason.MagicUnavailable : WildsReason.WrongMagic);
                // A zero can mean an incomplete read or an object still initializing.
                if (magic != 0)
                {
                    _candidates.Reject(address);
                    _batch.Reject(address);
                }
                continue;
            }

            nint basic = await Memory.ReadPtrAsync(
                address: address,
                offsets: AddressMap.GetOffsets("Monster::BasicData")
            );
            if (basic == 0 || _discovery.ShouldStop)
            {
                if (basic == 0)
                    WildsTrace.Current?.Candidate(stage, address, WildsReason.MissingBasicData);
                continue;
            }

            var data = await Memory.TryReadArrayAsync<MHWildsMonsterBasicData>(basic, 1);
            if (data is [var valid])
                _batch.Observe(address, valid);
            else
                WildsTrace.Current?.Candidate(stage, address, WildsReason.BasicReadFailed);
        }
    }

    [ScannableMethod]
    internal async Task GetWorldTimeAsync()
    {
        nint worldPointer = await Memory.ReadAsync<nint>(
            address: AddressMap.GetAbsolute("Game::WorldManager")
        );

        if (worldPointer.IsNullPointer())
        {
            WorldTime = TimeOnly.MinValue;
            return;
        }

        MHWildsWorldTime worldTime = await Memory.ReadAsync<MHWildsWorldTime>(worldPointer);

        double hours = Math.Floor(worldTime.Current / 100);
        double minutes = Math.Floor(worldTime.Current - (hours * 100));

        WorldTime = new TimeOnly((int)hours % 24, (int)(minutes / 100 * 60));
    }

    [ScannableMethod]
    internal async Task GetQuestAsync()
    {
        nint questPointer = await Memory.DerefAsync<nint>(
            address: AddressMap.GetAbsolute("Game::QuestManager"),
            offsets: AddressMap.GetOffsets("Quest::Data")
        );
        nint informationPointer = await Memory.DerefAsync<nint>(
            address: AddressMap.GetAbsolute("Game::QuestManager"),
            offsets: AddressMap.GetOffsets("Quest::CurrentInformation")
        );
        bool isQuestValid = !questPointer.IsNullPointer() && !informationPointer.IsNullPointer();

        if (!isQuestValid && _quest is null)
        {
            TimeElapsed = _stopwatch.ElapsedTicks / (float)TimeSpan.TicksPerSecond;
            return;
        }

        MHWildsQuestInformation quest = await Memory.ReadAsync<MHWildsQuestInformation>(questPointer);

        MHWildsCurrentQuestInformation information = await Memory.ReadAsync<MHWildsCurrentQuestInformation>(informationPointer);
        float timeLeft = information.MaxTimer - information.Timer;
        isQuestValid &= DateTimeExtensions.IsValidTimeSpan(timeLeft, TimeSpan.TicksPerMillisecond);

        bool isRetrying = await Memory.DerefAsync<byte>(
            address: AddressMap.GetAbsolute("Game::QuestManager"),
            offsets: AddressMap.GetOffsets("Quest::IsRetrying")
        ) != 0;

        bool hasStarted = information is { FailureState: 0, SuccessState: 0 };
        bool isOver = !hasStarted || !isQuestValid || isRetrying;

        if (_quest is not null && isOver)
        {
            _stopwatch.Restart();

            this.Dispatch(
                toDispatch: _onQuestEnd,
                data: new QuestEndEventArgs(
                    quest: _quest,
                    status: information.ToQuestStatus(),
                    timeElapsed: TimeElapsed
                )
            );

            _quest.Dispose();
            _quest = null;
            _monsterTargetKeyManager.ClearQuestTargets();
            _logger.Debug("Quest finished");
            return;
        }

        MHWildsEncryptedInteger encryptedDeaths = await Memory.DerefAsync<MHWildsEncryptedInteger>(
            address: AddressMap.GetAbsolute("Game::QuestManager"),
            offsets: AddressMap.GetOffsets("Quest::DieCount")
        );
        var data = new UpdateQuest
        {
            Information = information,
            Deaths = encryptedDeaths
        };

        MHWildsTargetKey[] targetKeys = await Memory.ReadArraySafeAsync<MHWildsTargetKey>(
            address: information.TargetKeysPointer,
            count: 20
        );

        if (_quest is null
            && hasStarted
            && isQuestValid)
        {
            MHWildsQuestDetails? details = quest.DetailsPointer.IsNullPointer() switch
            {
                false => await Memory.ReadAsync<MHWildsQuestDetails>(
                    address: quest.DetailsPointer
                ),
                _ => null
            };
            _quest = new MHWildsQuest(
                information: quest,
                details: details
            );

            _quest.Update(data);

            TimeElapsed = information.Timer / 1000;
            _monsterTargetKeyManager.SetQuestTargets(targetKeys);

            _monsterTargetKeyManager.ClearMonsters();
            await _player.GetPartyAsync();

            this.Dispatch(
                toDispatch: _onQuestStart,
                data: _quest
            );

            _logger.Debug($"Quest started: {_quest.Id}");
            return;
        }

        if (_quest is not null)
        {
            _monsterTargetKeyManager.SetQuestTargets(targetKeys);
            _quest.Update(data);
        }

        TimeElapsed = _quest is null
            ? 0.0f
            : information.Timer / 1000;
    }

    [ScannableMethod]
    internal async Task GetMoonAsync()
    {
        nint controllersPointer = await Memory.DerefAsync<nint>(
            address: AddressMap.GetAbsolute("Game::EnvironmentManager"),
            offsets: AddressMap.GetOffsets("Environment::Moon")
        );
        MHWildsMoonControllers controllers = await Memory.ReadAsync<MHWildsMoonControllers>(controllersPointer);

        nint[] moonPriorities = { controllers.Quest, controllers.Story, controllers.Main };

        foreach (nint moonPointer in moonPriorities)
        {
            MHWildsMoon moon = await Memory.ReadAsync<MHWildsMoon>(moonPointer);

            if (!moon.IsValid)
                continue;

            long decodedPhase = moon.Phase.Decode();

            Moon = decodedPhase switch
            {
                0 => MoonPhase.Full,
                1 => MoonPhase.WaningGibbous,
                2 => MoonPhase.ThirdQuarter,
                3 => MoonPhase.WaningCrescent,
                4 => MoonPhase.WaxingCrescent,
                5 => MoonPhase.FirstQuarter,
                6 => MoonPhase.WaxingGibbous,
                _ => MoonPhase.Full,
            };
            return;
        }
    }

    private void HandleMonsterRetained(MHWildsMonster monster, nint address) =>
        monster.BindTrace(_batch.Stage!, address, retained: true);

    private void HandleMonsterSpawn(
        nint address,
        MHWildsMonsterBasicData data)
    {
        var monster = new MHWildsMonster(
            process: Process,
            scanService: ScanService,
            address: address,
            basicData: data,
            cryptoService: _cryptoService,
            localizationRepository: _localizationRepository,
            targetKeyManager: _monsterTargetKeyManager
        );

        lock (Monsters)
            _monsters[address] = monster;
        monster.BindTrace(_batch.Stage!, address, retained: false);

        this.Dispatch(
            toDispatch: _onMonsterSpawn,
            data: monster
        );
    }

    private void HandleMonsterDespawn(nint address)
    {
        if (_monsters[address] is not { } monster)
            return;

        lock (Monsters)
            _monsters.Remove(address);
        WildsTrace.Current?.Observe(monster.TraceEntity, WildsStep.Publication, WildsReason.Removed);

        this.Dispatch(
            toDispatch: _onMonsterDespawn,
            data: monster
        );

        monster.Dispose();
    }

    public override void Dispose()
    {
        _discovery.Dispose();
        base.Dispose();
        _cryptoService.Dispose();
        _moonChanged.Dispose();
    }
}
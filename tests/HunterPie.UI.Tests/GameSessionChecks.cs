using HunterPie;
using HunterPie.Core.Architecture;
using HunterPie.Core.Architecture.Events;
using HunterPie.Core.Client;
using HunterPie.Core.Domain;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Process.Entity;
using HunterPie.Core.Domain.Process.Events;
using HunterPie.Core.Domain.Process.Internal;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.Input;
using HunterPie.UI.Overlay.Widgets.Abnormality;
using HunterPie.UI.Overlay.Widgets.Abnormality.ViewModel;
using HunterPie.Domain.Interfaces;
using HunterPie.Features.Game.Service;
using HunterPie.Features.Input;
using HunterPie.Features.Overlay.Services;
using HunterPie.Features.Overlay.Widgets;
using HunterPie.Features.Scan.Service;
using HunterPie.Integrations.Services;
using HunterPie.UI.Architecture.Overlay;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

internal static partial class Program
{
    private sealed class Watcher : IControllableWatcherService
    {
        public event EventHandler<ProcessEventArgs> ProcessStart;
        public event EventHandler<EventArgs> ProcessExit;
        public int Starts, Stops;
        public int Listeners => (ProcessStart?.GetInvocationList().Length ?? 0) +
            (ProcessExit?.GetInvocationList().Length ?? 0);

        public void Attach(IGameProcess process) => ProcessStart?.Invoke(this, new() { Game = process });
        public void Exit() => ProcessExit?.Invoke(this, EventArgs.Empty);
        public void Start(Func<Task> completion) => Starts++;
        public ValueTask DisposeAsync()
        {
            Stops++;
            return ValueTask.CompletedTask;
        }
    }

    private class Publisher : DispatchProxy
    {
        public GameProcessType Type;
        public bool Hud;
        public IPlayer Player;
        public int Reads;
        public int Disposals;
        public readonly Dictionary<string, Delegate> Events = new();
        public int Listeners => Events.Values.Sum(d => d?.GetInvocationList().Length ?? 0);

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "get_Player") return Player;
            if (method.Name == "get_Abnormalities") { Reads++; return Array.Empty<IAbnormality>(); }
            if (method.Name == "get_Type") return Type;
            if (method.Name == "get_IsHudOpen") return Hud;
            if (method.Name == "Dispose") { Disposals++; return null; }
            string key = method.Name.Split('_')[1];
            Events.TryGetValue(key, out Delegate current);
            Events[key] = method.Name.StartsWith("add_")
                ? Delegate.Combine(current, (Delegate)args[0])
                : Delegate.Remove(current, (Delegate)args[0]);
            return null;
        }
    }

    private sealed class Contexts : IGameContextService
    {
        public readonly List<Publisher> Games = new();
        public SmartEvent<EventArgs> Event;
        public Context Get(IGameProcess process)
        {
            var game = DispatchProxy.Create<IGame, Publisher>();
            Games.Add((Publisher)game);
            Event = new();
            Event.Hook((_, _) => { });
            return new Context(game, process);
        }
    }

    private sealed class Scans : IControllableScanService
    {
        public int Starts;
        public CancellationToken Token;
        public Task Drain = Task.CompletedTask;
        public Observable<long> ElapsedTime { get; } = new(0);
        public void Start(CancellationToken token) { Starts++; Token = token; }
        public Task DrainAsync() => Drain;
        public void Add(Scannable item) => throw new NotSupportedException();
        public void Remove(Scannable item) => throw new NotSupportedException();
    }

    private sealed class Widget : IWidgetInitializer
    {
        public int Loads, Unloads;
        public bool FailOnce;
        public Task Pending = Task.CompletedTask;
        public GameProcessType SupportedGames => GameProcessType.All;
        public Task LoadAsync(IContext context)
        {
            Loads++;
            if (FailOnce && Loads == 1) throw new InvalidOperationException("test load");
            return Pending;
        }
        public void Unload()
        {
            Unloads++;
            if (FailOnce) throw new InvalidOperationException("test unload");
        }
    }

    private sealed class Startup : IContextInitializer, IDisposable
    {
        public int Calls, Releases;
        public Task Pending = Task.CompletedTask;
        public Task InitializeAsync(IContext context)
        {
            Interlocked.Increment(ref Calls);
            return Pending;
        }
        public void Dispose() => Releases++;
    }

    private sealed class Keys : IHotkeyService
    {
        public readonly List<(string Name, Action Callback)> Registrations = new();
        public readonly List<int> Removed = new();
        public int Register(string key, Action callback)
        {
            Registrations.Add((key, callback));
            return key switch { "None" => 0, "Invalid" => -1, _ => Registrations.Count };
        }
        public void Unregister(int id) => Removed.Add(id);
    }

    private static void CheckWidgetFailure(bool shutdownOnExit)
    {
        var config = ClientConfig.Config;
        config.Client.ShouldShutdownOnGameExit.Value = shutdownOnExit;
        var watcher = new Watcher();
        var contexts = new Contexts();
        var scans = new Scans();
        var keys = new Keys();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var overlay = new OverlayManager(dispatcher, keys, config);
        var before = new Widget();
        var failed = new Widget { FailOnce = true };
        var after = new Widget();
        int shutdown = 0;
        var controller = new GameContextController(dispatcher, watcher, contexts, scans, overlay,
            new WidgetInitializers([before, failed, after]), []) { RequestShutdown = () => shutdown++ };
        controller.Subscribe();
        var process = DispatchProxy.Create<IGameProcess, Publisher>();
        var publisher = (Publisher)process;
        publisher.Type = GameProcessType.MonsterHunterRise;
        watcher.Attach(process);
        Until(() => scans.Starts == 1, "scanning after widget failure");
        watcher.Attach(process);
        Check(!controller.Completion.IsCompleted && !scans.Token.IsCancellationRequested &&
            before.Loads == 1 && before.Unloads == 0 && after.Loads == 1 && after.Unloads == 0 &&
            failed.Loads == 1 && failed.Unloads == 1, "only failed widget rolled back");
        Check(contexts.Games.Count == 1 && contexts.Games[0].Listeners == 1 && publisher.Listeners == 2 &&
            keys.Registrations.Count == 2 && keys.Removed.Count == 0 && shutdown == 0,
            $"same live game retains one attachment, shutdown setting {shutdownOnExit}");

        // Close the client while the game is still running. No synthetic Exit.
        var closing = controller.DisposeAsync().AsTask();
        Until(() => closing.IsCompletedSuccessfully, "close recovered session");
        Check(scans.Starts == 1 && scans.Token.IsCancellationRequested && shutdown == 0 &&
            contexts.Games[0].Disposals == 1 && publisher.Listeners == 0 && watcher.Listeners == 0 &&
            before.Unloads == 1 && failed.Unloads == 1 && after.Unloads == 1 &&
            keys.Removed.Order().SequenceEqual([1, 2]), "recovered session cleans up once");
    }

    private static void CheckGameSessions()
    {
        new HunterPie.Internal.Initializers.MapperFactoryInitializer().Init().GetAwaiter().GetResult();
        CheckWidgetFailure(true);
        CheckWidgetFailure(false);
        var config = ClientConfig.Config;
        var watcher = new Watcher();
        var contexts = new Contexts();
        var scans = new Scans();
        var startup = new Startup();
        var keys = new Keys();
        var overlay = new OverlayManager(Dispatcher.CurrentDispatcher, keys, config);
        var widget = new Widget();
        int shutdown = 0, saves = 0;
        var controller = new GameContextController(Dispatcher.CurrentDispatcher, watcher, contexts, scans,
            overlay, new WidgetInitializers([widget]), [startup]) { RequestShutdown = () => shutdown++ };
        using var unrelated = new SmartEvent<EventArgs>();
        unrelated.Hook((_, _) => { });
        var client = new MainApplication(() => Task.CompletedTask, controller, watcher, () => saves++);
        client.Start().GetAwaiter().GetResult();
        client.Start().GetAwaiter().GetResult();
        controller.Subscribe();
        Check(watcher.Listeners == 2 && watcher.Starts == 1, "one watcher start and subscription pair");

        var a = DispatchProxy.Create<IGameProcess, Publisher>();
        var b = DispatchProxy.Create<IGameProcess, Publisher>();
        var first = (Publisher)a;
        var second = (Publisher)b;
        first.Type = GameProcessType.MonsterHunterWorld;
        second.Type = GameProcessType.MonsterHunterWilds;
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        widget.Pending = delayed.Task;
        watcher.Attach(a);
        watcher.Attach(a);
        Until(() => widget.Loads == 1, "pending widget");
        Check(scans.Starts == 0 && first.Listeners == 2 && contexts.Games[0].Listeners == 1,
            "widget completion gates scan and subscriptions are unique");
        var focus = (EventHandler<EventArgs>)first.Events["Focus"];
        var blur = (EventHandler<EventArgs>)first.Events["Blur"];
        var hud = (EventHandler<IGame>)contexts.Games[0].Events["OnHudStateChange"];
        focus(a, EventArgs.Empty);
        contexts.Games[0].Hud = true;
        hud(null, (IGame)contexts.Games[0]);
        Check(overlay.IsGameFocused && overlay.IsGameHudVisible, "focus and HUD forwarded");
        blur(a, EventArgs.Empty);
        bool enabled = config.Overlay.IsEnabled.Value;
        keys.Registrations[0].Callback();
        keys.Registrations[1].Callback();
        Check(!overlay.IsGameFocused && overlay.IsDesignModeEnabled && config.Overlay.IsEnabled.Value != enabled,
            "blur and both hotkeys forwarded");
        config.Overlay.IsEnabled.Value = enabled;
        var oldEvent = contexts.Event;
        watcher.Exit();
        watcher.Exit();
        config.Overlay.ToggleVisibility = "Alt+O";
        watcher.Attach(b);
        Check(contexts.Games.Count == 1 && contexts.Games[0].Disposals == 0, "restart waits for old widget");
        delayed.SetResult();
        Until(() => scans.Starts == 1, "replacement scanning");
        Check(first.Listeners == 0 && contexts.Games[0].Listeners == 0 && contexts.Games[0].Disposals == 1 &&
            widget.Unloads == 1 && startup.Releases == 1 && keys.Removed.Order().SequenceEqual([1, 2]),
            "first attachment released exactly once");
        Check(oldEvent.References.Count == 0 && unrelated.References.Count == 1, "session-local smart events");
        focus(a, EventArgs.Empty);
        hud(null, (IGame)contexts.Games[0]);
        keys.Registrations[0].Callback();
        keys.Registrations[1].Callback();
        Check(!overlay.IsDesignModeEnabled && !overlay.IsGameFocused && !overlay.IsGameHudVisible &&
            config.Overlay.IsEnabled.Value == enabled && keys.Registrations[3].Name == "Alt+O",
            "stale delegates ignored and new settings used");

        var drain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scans.Drain = drain.Task;
        config.Client.ShouldShutdownOnGameExit.Value = true;
        watcher.Exit();
        Until(() => scans.Token.IsCancellationRequested, "cancel scan");
        Check(contexts.Games[1].Disposals == 0 && shutdown == 0, "context survives pending scan");
        drain.SetResult();
        Until(() => controller.Completion.IsCompletedSuccessfully, "exit after scan");
        Check(shutdown == 1 && contexts.Games[1].Disposals == 1, "shutdown requested after game exit");
        config.Client.ShouldShutdownOnGameExit.Value = false;

        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        startup.Pending = pending.Task;
        watcher.Attach(b);
        Until(() => Volatile.Read(ref startup.Calls) == 3, "pending context startup");
        Task closing = client.DisposeAsync().AsTask();
        _ = client.DisposeAsync();
        watcher.Attach(a);
        Check(watcher.Listeners == 0 && !closing.IsCompleted && saves == 0, "closing rejects new starts");
        pending.SetResult();
        Until(() => closing.IsCompletedSuccessfully, "shutdown drain");
        Check(saves == 1 && watcher.Stops == 1 && keys.Removed.Count == 6 && contexts.Games.Count == 3 &&
            contexts.Games[2].Disposals == 1 && startup.Releases == 3 && scans.Starts == 1 &&
            second.Listeners == 0 && shutdown == 1, "shutdown saves once after releasing attached session");

        config.Overlay.ToggleDesignMode = "None";
        config.Overlay.ToggleVisibility = "Invalid";
        var disabled = new Context(DispatchProxy.Create<IGame, Publisher>(), a);
        overlay.Setup(disabled);
        overlay.Setup(disabled);
        overlay.Dispose();
        overlay.Dispose();
        Check(keys.Registrations.Count == 8 && keys.Removed.Count == 6 && first.Listeners == 0,
            "disabled and failed hotkeys never released as owned IDs");
        config.Overlay.ToggleDesignMode = "ScrollLock";
        config.Overlay.ToggleVisibility = "Ctrl+Alt+O";

        var player = DispatchProxy.Create<IPlayer, Publisher>();
        ((Publisher)disabled.Game).Player = player;
        var bar = new AbnormalityBarViewModel(new());
        var handler = new AbnormalityWidgetContextHandler(disabled, bar.Config, bar);
        var source = (Publisher)player;
        Check(source.Listeners == 2, "abnormality widget subscribed");
        handler.UnhookEvents();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Check(source.Listeners == 0 && source.Reads == 0, "queued widget refresh skipped after detach");

        int calls = 0, releases = 0;
        using var service = new HotkeyService(1, (_, _, _, key) => key != 'B', (_, _) => ++releases > 1);
        Check(service.Register("None", () => { }) == 0 && service.Register("Ctrl+B", () => { }) == -1 &&
            service.Register("Invalid", () => { }) == -1, "disabled and failed registrations");
        int id = service.Register("Alt+A", () => calls++);
        service.Unregister(0);
        service.Unregister(-1);
        service.Unregister(id + 1);
        Check(releases == 0 && service.Dispatch(id) && calls == 1, "unknown IDs leave valid hotkey active");
        service.Unregister(id);
        service.Unregister(id);
        Check(!service.Dispatch(id) && releases == 1, "native failure retires callback");
        service.Dispose();
        Check(releases == 2, "failed unregister retried on final disposal");
    }
}

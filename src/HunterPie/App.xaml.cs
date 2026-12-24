using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Domain.Dialog;
using HunterPie.Core.Observability.Logging;
using HunterPie.DI;
using HunterPie.Features.Debug.Mocks;
using HunterPie.Internal;
using HunterPie.Internal.Initializers;
using HunterPie.Internal.Tray;
using HunterPie.Platforms;
using HunterPie.UI.Main.Views;
using HunterPie.Usecases;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace HunterPie;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private readonly ILogger _logger = LoggerFactory.Create();
    private static bool _restartRequested;
    internal static bool ReadyToClose { get; private set; }
    internal static bool IsClosing { get; private set; }

    private static MainView Window => DependencyContainer.Get<MainView>();
    private static MainApplication MainApplication => DependencyContainer.Get<MainApplication>();

    protected override async void OnStartup(StartupEventArgs e)
    {
        CheckForRunningInstances();

        base.OnStartup(e);

        await InitializerManager.InitializeCore();

        SupportedPlatformUseCase.Execute();

        DependencyProvider.LoadModules();
        await InitializerManager.InitializeAsync();

        if (!CheckIfHunterPiePathIsSafe())
            return;
        SetupLanguage();
        SetupFrameRate();
        SetupRenderingMode();
        InitializerManager.InitializeGUI();
        await InitializeMainView();
        if (IsClosing)
            return;

        DependencyContainer.Get<WidgetMocksProvider>()
            .MockEnabled();

        SetUiThreadPriority();
    }

    // WPF OnExit is synchronous and runs after window destruction. Drain
    // sessions before Shutdown so the dispatcher and HWND are still usable.
    internal static async void RequestShutdown()
    {
        if (IsClosing)
            return;
        IsClosing = true;
        // Ensure OnClosing returns before Shutdown tries to close the window.
        await Dispatcher.Yield();
        try
        {
            await MainApplication.DisposeAsync();
        }
        finally
        {
            try
            {
                DependencyContainer.Get<HotkeyInitializer>().Dispose();
            }
            finally
            {
                ReadyToClose = true;
                Current.Shutdown();
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        HunterPie.UI.Diagnostics.PerformanceLog.Current.StopForExit();
        InitializerManager.Unload();
        base.OnExit(e);

        // The new instance terminates an existing client at startup. Only
        // launch it after this instance has drained its recording.
        if (_restartRequested)
            Process.Start(ClientInfo.ClientFileName);
    }

    private bool CheckIfHunterPiePathIsSafe()
    {
        bool isSafe = VerifyHunterPiePathUseCase.Invoke();

        if (isSafe)
            return true;

        DialogManager.Warn(
            "Unsafe path",
            "It looks like you're executing HunterPie directly from the zip file. Please extract it first before running the client.",
            NativeDialogButtons.Accept
        );

        RequestShutdown();
        return false;
    }

    private void SetupLanguage()
    {
        string fileName = ClientConfig.Config.Client.Language.Current;
        string language = fileName[..^".xml".Length];
        Thread.CurrentThread.CurrentCulture = new CultureInfo(language);
        Thread.CurrentThread.CurrentUICulture = new CultureInfo(language);
        FrameworkElement.LanguageProperty.OverrideMetadata(
            forType: typeof(FrameworkElement),
            typeMetadata: new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(language))
        );
    }

    private void SetupFrameRate()
    {
        if (!ClientConfig.Config.Client.IsFramePerSecondLimitEnabled)
            return;

        Timeline.DesiredFrameRateProperty.OverrideMetadata(
            forType: typeof(Timeline),
            typeMetadata: new FrameworkPropertyMetadata { DefaultValue = (int)ClientConfig.Config.Client.RenderFramePerSecond.Current }
        );
    }

    private void SetupRenderingMode()
    {
        RenderOptions.ProcessRenderMode = ClientConfig.Config.Client.Render == RenderingStrategy.Hardware
            ? RenderMode.Default
            : RenderMode.SoftwareOnly;
    }

    private async Task InitializeMainView()
    {
        _logger.Info("Initializing HunterPie client UI");

        await MainApplication.Start();
        if (IsClosing)
            return;
        MainWindow = Window;

        SetupTrayIcon();

        if (ClientConfig.Config.Client.EnableSeamlessStartup)
            return;

        Window.Show();
    }

    private void CheckForRunningInstances()
    {
        Process[] processes = Process.GetProcessesByName("HunterPie")
            .Where(p => p.Id != Environment.ProcessId
                    && p.MainModule?.FileName == ClientInfo.ClientFileName)
            .ToArray();

        foreach (Process process in processes)
            process.Kill();
    }

    private void SetUiThreadPriority() => Dispatcher.Thread.Priority = ThreadPriority.Highest;

    private void OnTrayShowClick(object? sender, EventArgs e)
    {
        Window.Show();
        Window.WindowState = WindowState.Normal;
        Window.Focus();
    }

    private void OnTrayClockClick(object? sender, EventArgs e)
    {
        Window.Close();
    }

    private void SetupTrayIcon()
    {
        TrayService.AddDoubleClickHandler(OnTrayShowClick);

        if (TrayService.AddItem("Show") is { } showButton)
            showButton.Click += OnTrayShowClick;

        if (TrayService.AddItem("Close") is { } closeButton)
            closeButton.Click += OnTrayClockClick;
    }

    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        _logger.Error(e.Exception.ToString());
    }

    public static async void Restart()
    {
        await Window.Dispatcher.InvokeAsync(Window.Hide);

        _restartRequested = true;
        RequestShutdown();
    }
}
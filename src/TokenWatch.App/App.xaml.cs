using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TokenWatch.App.Platform;
using TokenWatch.App.Theme;
using TokenWatch.App.Tray;
using TokenWatch.App.Views;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Scheduling;
using TokenWatch.Core.Storage;

namespace TokenWatch.App;

public partial class App : Application
{
    private const string MutexName = @"Local\TokenWatch.SingleInstance";
    private const string FakeSwitch = "--fake";
    private const string FakeSignedOutSwitch = "--fake=signed-out";
    private const string FakeRisingSwitch = "--fake=rising";
    private const string FakeBestToolSwitch = "--fake=switch";

    private static readonly TimeSpan RedrawInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<ToolId, UsageHistory> _history = [];

    private Mutex? _instance;
    private ILoggerFactory? _logs;
    private ILogger _log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    private DisplayOptions _options = new(Language.German, TimeZoneInfo.Local);
    private SettingsStore? _settings;
    private Notifier? _notifier;
    private SettingsWindow? _settingsWindow;
    private HttpClient? _http;
    private UsageCoordinator? _coordinator;
    private ClaudeLogScanner? _scanner;
    private ProviderContext? _context;
    private CopilotCredentials? _copilot;
    private Task? _run;
    private ThemeManager? _theme;
    private string _icons = "";
    private TrayHost? _tray;
    private PopoverWindow? _popover;
    private ReadoutHolds? _holds;
    private ReadoutHost? _readout;
    private GlobalHotkey? _hotkey;
    private PauseWatcher? _pauses;
    private DispatcherTimer? _redraw;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst)
        {
            _instance.Dispose();
            _instance = null;
            Shutdown();
            return;
        }

        var fake = e.Args.FirstOrDefault(arg => arg is FakeSwitch or FakeSignedOutSwitch or FakeRisingSwitch or FakeBestToolSwitch);
        var paths = new StoragePaths(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TokenWatch"));

        // Icons come from the real folder in a fake run too, so a look with sample values shows them.
        _icons = paths.Icons;
        var iconPaths = paths;
        if (fake is not null)
        {
            paths = paths.ForFake();
        }

        _logs = TokenWatchLog.CreateFactory(paths);
        _log = _logs.CreateLogger("TokenWatch.App");
        WatchFailures();
        _log.LogInformation("App started, fake mode: {Fake}", fake ?? "off");

        var storageLog = _logs.CreateLogger("TokenWatch.Storage");

        // The language is read once, the settings window says a change needs a restart.
        _settings = new SettingsStore(paths, storageLog);
        var settings = _settings;
        _options = new DisplayOptions(settings.Current.Language.Resolve(CultureInfo.CurrentUICulture), TimeZoneInfo.Local)
        {
            WorkWeek = settings.Current.WorkWeek(TimeZoneInfo.Local),
        };
        _notifier = new Notifier(new ThresholdStore(paths, storageLog), _options.Language, _log);

        _http = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            MaxConnectionsPerServer = 4,
        })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };

        var context = _context = new ProviderContext(_http, paths, _clock)
        {
            Log = _logs.CreateLogger("TokenWatch.Providers"),
            Credentials = new WindowsCredentialStore(),
        };
        if (fake is not null)
        {
            // Before the history loads, so the charts start from the seeded files.
            // Same zone as the scanner, so seeded logs and days land on the same dates.
            FakeData.Seed(paths, _clock.GetUtcNow(), _clock.LocalTimeZone, storageLog);
        }

        _scanner = new ClaudeLogScanner(fake is null ? context : FakeData.ScannerContext(context));
        var providers = Providers(fake);
        _copilot = providers.OfType<CopilotProvider>().FirstOrDefault()?.Credentials
            ?? new CopilotCredentials(new GhCli(), Environment.GetEnvironmentVariable);
        _coordinator = new UsageCoordinator(providers, context, new SnapshotCache(paths, storageLog), _options.Language);
        _coordinator.SetDisabled(settings.Current.DisabledTools());
        foreach (var provider in providers)
        {
            _history[provider.Id] = new UsageHistory(provider.Id, paths, _options.TimeZone, storageLog);
        }

        Logo.Load(iconPaths, _log);
        Logo.Colors = settings.Current.IconColors;
        _theme = new ThemeManager(this, settings.Current.ColorScheme);

        var coordinator = _coordinator;
        var scanner = _scanner;
        var notifier = _notifier;
        var holds = _holds = new ReadoutHolds(paths, storageLog);
        _popover = new PopoverWindow(
            _options,
            settings,
            _clock,
            coordinator.PopoverOpened,
            new ChartSources(_history, () => scanner.Days, PricingTable.LoadEmbedded()),
            new ResetSwitch(
                (tool, state) => notifier.IsMuted(tool, state, _clock.GetUtcNow()),
                (tool, state, muted) =>
                {
                    if (muted)
                    {
                        notifier.Mute(tool, state);
                    }
                    else
                    {
                        notifier.Unmute(tool);
                    }
                }),
            new ResetSwitch(
                (tool, state) => holds.IsHidden(tool, state, _clock.GetUtcNow()),
                (tool, state, hidden) =>
                {
                    if (hidden)
                    {
                        holds.Hide(tool, state);
                    }
                    else
                    {
                        holds.Show(tool);
                    }

                    Redraw();
                }),
            OpenSettings,
            _log);
        _tray = new TrayHost(
            ShellText.For(_options.Language),
            AppInfo.ExePath,
            () => _popover.Toggle(ScreenInfo.Cursor()),
            OpenSettings,
            () => settings.Current.ReadoutEnabled ? settings.Current.ReadoutDocked : null,
            ToggleDock,
            Shutdown);
        var tray = _tray;
        _readout = new ReadoutHost(
            tool => _popover.Toggle(ScreenInfo.Cursor(), tool),
            tray.ShowMenu,
            SaveReadoutPosition,
            _log);
        _theme.Changed += () =>
        {
            _tray.RebuildMenus();
            _settingsWindow?.ApplyTheme();
            Redraw();
        };
        UpdateHotkey(settings.Current);
        settings.Changed += UpdateHotkey;
        settings.Changed += current => _options = _options with { WorkWeek = current.WorkWeek(_options.TimeZone) };
        settings.Changed += current => coordinator.SetDisabled(current.DisabledTools());
        settings.Changed += current => _theme.SetScheme(current.ColorScheme);
        settings.Changed += current => Logo.Colors = current.IconColors;
        settings.Changed += _ => Redraw();
        // A fake run never touches the Run key, its settings live apart from the real ones.
        if (fake is null)
        {
            UpdateAutostart(settings.Current);
            settings.Changed += UpdateAutostart;
        }

        _pauses = new PauseWatcher(coordinator, _log);

        Redraw();
        _popover.OpenPinned();

        coordinator.Updated += states => Dispatcher.BeginInvoke(() => OnUpdated(states));
        _run = Task.Run(() => coordinator.RunAsync(_stop.Token));
        ScanTokens();

        _redraw = new DispatcherTimer { Interval = RedrawInterval };
        _redraw.Tick += (_, _) =>
        {
            _pauses.Check();
            ScanTokens();
            Redraw();
        };
        _redraw.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _redraw?.Stop();
        _stop.Cancel();
        WaitForCoordinator();

        foreach (var history in _history.Values)
        {
            history.Flush();
        }

        _pauses?.Dispose();
        _hotkey?.Dispose();
        _settingsWindow?.Close();
        _readout?.Dispose();
        _tray?.Dispose();
        _popover?.Quit();
        _theme?.Dispose();
        _http?.Dispose();
        _log.LogInformation("App stopped");
        _logs?.Dispose();
        _instance?.ReleaseMutex();
        _instance?.Dispose();

        base.OnExit(e);
    }

    private IReadOnlyList<IUsageProvider> Providers(string? fake)
    {
        if (fake is null)
        {
            return
            [
                new ClaudeProvider(_options.Language),
                new CodexProvider(language: _options.Language),
                new CopilotProvider(_options.Language),
            ];
        }

        var scenario = fake switch
        {
            FakeSignedOutSwitch => FakeScenario.SignedOut,
            FakeRisingSwitch => FakeScenario.Rising,
            FakeBestToolSwitch => FakeScenario.Switch,
            _ => FakeScenario.Normal,
        };
        return
        [
            new FakeUsageProvider(ToolId.Claude, scenario, _options.Language),
            new FakeUsageProvider(ToolId.Codex, scenario, _options.Language),
            new FakeUsageProvider(ToolId.Copilot, scenario, _options.Language),
        ];
    }

    private void WatchFailures()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogFatal(e.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, e) => LogFatal(e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogFatal(e.Exception);
    }

    private void LogFatal(Exception? exception) =>
        _log.LogCritical("Unhandled: {Error}", exception is null ? "unknown" : LogSafety.Describe(exception));

    private void OnUpdated(IReadOnlyDictionary<ToolId, ProviderState> states)
    {
        var now = _clock.GetUtcNow();
        foreach (var (tool, state) in states)
        {
            if (_history.TryGetValue(tool, out var history))
            {
                history.Record(state, now, week: _options.WorkWeek);
            }
        }

        Notify(states, now);
        Show(states, now);
    }

    private void Notify(IReadOnlyDictionary<ToolId, ProviderState> states, DateTimeOffset now)
    {
        if (_notifier is not { } notifier || _settings is not { } settings)
        {
            return;
        }

        foreach (var notice in notifier.Evaluate(states, NoticeSettings.From(settings.Current) with { WorkWeek = _options.WorkWeek }, now))
        {
            _log.LogInformation("Notice: {Kind} for {Tool}", notice.Kind, notice.Tool);
            Show(notice);
        }
    }

    private void SendTestNotice()
    {
        if (_notifier is { } notifier)
        {
            _log.LogInformation("Test notice sent");
            Show(notifier.Test());
        }
    }

    private void Show(Notice notice)
    {
        if (_tray?.Notify(notice) != true)
        {
            _log.LogWarning("Notice not shown, no tray icon yet");
        }
    }

    // Only one window: a second open brings the first one back.
    private void OpenSettings()
    {
        if (_settings is not { } settings || _context is not { } context || _copilot is not { } copilot)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(
                settings,
                _options.Language,
                SendTestNotice,
                () => _theme?.AppsAreLight ?? false,
                new SignIns(
                    tool => SignInSources.Detect(tool, context, copilot),
                    context.Credentials,
                    () =>
                    {
                        copilot.Forget();
                        _coordinator?.Wake();
                    }),
                AppInfo.Version,
                () => AutostartRegistry.IsBlocked(_log),
                _icons,
                _log);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    // Off by default: the combination is global and may clash with other apps.
    private void UpdateHotkey(AppSettings settings)
    {
        if (settings.HotkeyEnabled == (_hotkey is not null) || _popover is not { } popover)
        {
            return;
        }

        if (settings.HotkeyEnabled)
        {
            _hotkey = new GlobalHotkey(() => popover.Toggle(null), _log);
        }
        else
        {
            _hotkey?.Dispose();
            _hotkey = null;
        }

        _log.LogInformation("Hotkey enabled: {Enabled}", settings.HotkeyEnabled);
    }

    // Checked at every start, so a moved or replaced folder fixes the path. Unchanged values write nothing.
    private void UpdateAutostart(AppSettings settings) =>
        AutostartRegistry.Apply(settings.StartWithWindows, AppInfo.ExePath, _log);

    // The scanner throttles itself to its interval, a call between scans returns at once.
    private async void ScanTokens()
    {
        if (_scanner is not { } scanner)
        {
            return;
        }

        try
        {
            if (await scanner.ScanIfDueAsync(_stop.Token))
            {
                Redraw();
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
            _log.LogDebug("Log scan cancelled, the app is stopping");
        }
        catch (Exception exception)
        {
            _log.LogWarning("Log scan failed: {Error}", LogSafety.Describe(exception));
        }
    }

    private void Redraw()
    {
        if (_coordinator is { } coordinator)
        {
            Show(coordinator.States, _clock.GetUtcNow());
        }
    }

    private void Show(IReadOnlyDictionary<ToolId, ProviderState> states, DateTimeOffset now)
    {
        var numbers = _settings?.Current.TrayNumbers ?? true;
        var models = TrayDisplay.NumberTools(states, numbers)
            .Select(tool => TrayDisplay.Describe(states[tool], _options, now))
            .ToList();
        var app = TrayDisplay.AppIcon(states, _options, now, AppInfo.Version, numbers);

        _tray?.Show(app, models, _theme?.TaskbarIsLight ?? false);
        _popover?.Update(states);
        ShowReadout(states, now);
    }

    private void ShowReadout(IReadOnlyDictionary<ToolId, ProviderState> states, DateTimeOffset now)
    {
        if (_readout is not { } readout || _settings is not { } settings)
        {
            return;
        }

        var model = ReadoutDisplay.Describe(
            states,
            ReadoutOptions.From(settings.Current),
            _options,
            now,
            tool => _holds?.IsHidden(tool, states[tool], now) == true);
        readout.Show(model, settings.Current, _theme?.TaskbarIsLight ?? false);
    }

    // From the menu, the same switch as in the settings.
    private void ToggleDock()
    {
        if (_settings is not { } settings)
        {
            return;
        }

        try
        {
            settings.Save(settings.Current with { ReadoutDocked = !settings.Current.ReadoutDocked });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Readout dock state not saved: {Error}", LogSafety.Describe(exception));
        }
    }

    private void SaveReadoutPosition(double left, double top)
    {
        if (_settings is not { } settings)
        {
            return;
        }

        try
        {
            settings.Save(settings.Current with { ReadoutLeft = left, ReadoutTop = top });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The window stays where it was dropped, only the next start forgets it.
            _log.LogWarning("Readout position not saved: {Error}", LogSafety.Describe(exception));
        }
    }

    private void WaitForCoordinator()
    {
        if (_run is null)
        {
            return;
        }

        try
        {
            _run.Wait(StopTimeout);
        }
        catch (AggregateException exception)
        {
            _log.LogWarning("Coordinator stopped with: {Error}", LogSafety.Describe(exception));
        }
    }
}

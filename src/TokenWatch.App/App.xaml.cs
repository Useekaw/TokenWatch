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

    private static readonly TimeSpan RedrawInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly DisplayOptions _options = new(Language.German, TimeZoneInfo.Local);
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<ToolId, UsageHistory> _history = [];

    private Mutex? _instance;
    private ILoggerFactory? _logs;
    private ILogger _log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    private HttpClient? _http;
    private UsageCoordinator? _coordinator;
    private ClaudeLogScanner? _scanner;
    private Task? _run;
    private ThemeManager? _theme;
    private TrayHost? _tray;
    private PopoverWindow? _popover;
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

        var fake = e.Args.FirstOrDefault(arg => arg is FakeSwitch or FakeSignedOutSwitch);
        var paths = new StoragePaths(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TokenWatch"));
        if (fake is not null)
        {
            paths = paths.ForFake();
        }

        _logs = TokenWatchLog.CreateFactory(paths);
        _log = _logs.CreateLogger("TokenWatch.App");
        WatchFailures();
        _log.LogInformation("App started, fake mode: {Fake}", fake is not null);

        _http = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            MaxConnectionsPerServer = 4,
        })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };

        var context = new ProviderContext(_http, paths, _clock) { Log = _logs.CreateLogger("TokenWatch.Providers") };
        if (fake is not null)
        {
            // Before the history loads, so the charts start from the seeded files.
            FakeData.Seed(paths, _clock.GetUtcNow(), _options.TimeZone);
        }

        // The fake mode reads its own sample logs, never the real ones.
        _scanner = new ClaudeLogScanner(fake is null ? context : context with { ConfigDirectory = FakeData.ClaudeHome(paths) });
        var providers = Providers(fake);
        _coordinator = new UsageCoordinator(providers, context, new SnapshotCache(paths), _options.Language);
        foreach (var provider in providers)
        {
            _history[provider.Id] = new UsageHistory(provider.Id, paths, _options.TimeZone);
        }

        _theme = new ThemeManager(this);

        var coordinator = _coordinator;
        var scanner = _scanner;
        _popover = new PopoverWindow(
            _options,
            new SettingsStore(paths),
            _clock,
            coordinator.PopoverOpened,
            new ChartSources(_history, () => scanner.Days, PricingTable.LoadEmbedded()),
            _log);
        _tray = new TrayHost(
            ShellText.For(_options.Language),
            () => _popover.Toggle(ScreenInfo.Cursor()),
            Shutdown);
        _theme.Changed += () =>
        {
            _tray.RebuildMenus();
            Redraw();
        };
        _hotkey = new GlobalHotkey(() => _popover.Toggle(null), _log);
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
            return [new ClaudeProvider(_options.Language), new CodexProvider(language: _options.Language)];
        }

        var scenario = fake == FakeSignedOutSwitch ? FakeScenario.SignedOut : FakeScenario.Normal;
        return
        [
            new FakeUsageProvider(ToolId.Claude, scenario, _options.Language),
            new FakeUsageProvider(ToolId.Codex, scenario, _options.Language),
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
                history.Record(state, now);
            }
        }

        Show(states, now);
    }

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
        var models = TrayDisplay.VisibleTools(states)
            .Select(tool => TrayDisplay.Describe(states[tool], _options, now))
            .ToList();

        _tray?.Show(models, _theme?.TaskbarIsLight ?? false);
        _popover?.Update(states);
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

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using TokenWatch.App.Platform;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;
using TokenWatch.Core.Storage;

namespace TokenWatch.App.Views;

// Local data behind the chart cards. Tokens exist for Claude only, the design defines no Codex logs.
public sealed record ChartSources(
    IReadOnlyDictionary<ToolId, UsageHistory> History,
    Func<IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>> ClaudeTokens,
    PricingTable Pricing);

public partial class PopoverWindow : Window
{
    private const double PanelWidth = 300;
    private const double ShadowMargin = 24;
    private static readonly uint OwnProcess = (uint)Environment.ProcessId;

    private readonly DisplayOptions _options;
    private readonly ShellText _text;
    private readonly SettingsStore _store;
    private readonly TimeProvider _clock;
    private readonly PopoverToggle _toggle;
    private readonly Action _opened;
    private readonly ILogger _log;
    private readonly ChartSources _charts;
    private readonly ChartText _chartText;
    private readonly UsageFormatter _format;
    private readonly TokenUsageTable _tokens;
    private readonly Dictionary<ToolId, RadioButton> _tabs = [];
    private readonly ForegroundWatcher _foreground;
    private IReadOnlyDictionary<ToolId, ProviderState> _states = new Dictionary<ToolId, ProviderState>();
    private AppSettings _settings;
    private ToolId? _selected;
    private string? _tokenModel;
    private ScreenPoint? _anchor;
    private bool _quitting;

    public PopoverWindow(
        DisplayOptions options,
        SettingsStore store,
        TimeProvider clock,
        Action opened,
        ChartSources charts,
        ILogger log)
    {
        InitializeComponent();

        _options = options;
        _text = ShellText.For(options.Language);
        _store = store;
        _clock = clock;
        _toggle = new PopoverToggle(clock);
        _opened = opened;
        _log = log;
        _charts = charts;
        _chartText = ChartText.For(options.Language);
        _format = new UsageFormatter(options.Language);
        _tokens = new TokenUsageTable(charts.Pricing, options.Language);
        _settings = store.Load();

        Pin.IsChecked = _settings.PopoverPinned;
        UpdatePinToolTip();
        Settings.ToolTip = _text.Settings;
        Version.Text = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);

        // Off the UI thread's hook call stack: the event can arrive while a click is being handled.
        _foreground = new ForegroundWatcher(hwnd => Dispatcher.BeginInvoke(() => OnForeground(hwnd)));
        Closing += (_, e) => e.Cancel = !_quitting;
    }

    private bool Pinned => Pin.IsChecked == true;

    public void Quit()
    {
        _quitting = true;
        _foreground.Dispose();
        Close();
    }

    public void Toggle(ScreenPoint? anchor)
    {
        _log.LogDebug("Popover toggle, visible: {Visible}, may open: {MayOpen}", IsVisible, _toggle.MayOpen());

        if (IsVisible)
        {
            if (!Pinned)
            {
                Dismiss();
            }

            return;
        }

        if (_toggle.MayOpen())
        {
            Open(anchor);
        }
    }

    public void OpenPinned()
    {
        if (Pinned)
        {
            Open(null);
        }
    }

    public void Open(ScreenPoint? anchor)
    {
        _anchor = anchor;
        Scroller.ScrollToTop();
        Render();
        Show();
        Reposition();
        Activate();
        NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        _opened();
    }

    public void Update(IReadOnlyDictionary<ToolId, ProviderState> states)
    {
        _states = states;
        if (IsVisible)
        {
            Render();
        }
    }

    private void Dismiss()
    {
        _toggle.Dismissed();
        Hide();
    }

    private void OnForeground(nint hwnd)
    {
        if (!IsVisible || hwnd == 0)
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
        var isPopover = hwnd == new WindowInteropHelper(this).Handle;
        var closes = PopoverToggle.ClosesOnForeground(
            Pinned, isPopover, process == OwnProcess, NativeMethods.IsWindowVisible(hwnd));

        _log.LogDebug("Foreground changed, popover: {IsPopover}, closes: {Closes}", isPopover, closes);
        if (closes)
        {
            Dismiss();
        }
    }

    private void Render()
    {
        var now = _clock.GetUtcNow();
        RenderTabs();

        if (_selected is not { } tool || !_states.TryGetValue(tool, out var state))
        {
            return;
        }

        Status.Text = UsageDisplay.DescribeStatus(state, _options, now).Text;
        RenderContent(PopoverContent.Describe(state, _options, now));
        RenderCharts(tool, now);
    }

    private void RenderTabs()
    {
        foreach (var tool in _states.Keys.Order().Where(tool => !_tabs.ContainsKey(tool)))
        {
            var tab = new RadioButton { Content = tool.ToString(), Style = (Style)FindResource("TabButton"), GroupName = "tools" };
            tab.Checked += (_, _) => Select(tool);
            _tabs[tool] = tab;
            Tabs.Children.Add(tab);
        }

        if (_selected is null && _tabs.Count > 0)
        {
            var first = _states.Keys.Order().FirstOrDefault(tool => _states[tool].IsConfigured, _tabs.Keys.Min());
            _tabs[first].IsChecked = true;
        }
    }

    private void Select(ToolId tool)
    {
        _selected = tool;
        Scroller.ScrollToTop();
        Render();
    }

    private void RenderContent(TabContent content)
    {
        // Keeps the scroll position, a refresh must not jump away from a chart being read.
        Body.Children.Clear();

        if (content.Hint is { } hint)
        {
            Body.Children.Add(new TextBlock
            {
                Text = hint,
                Style = (Style)FindResource("SmallText"),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 16, 8, 16),
            });
        }

        foreach (var meter in content.Cards)
        {
            var card = new LimitCard();
            card.Show(meter);
            Body.Children.Add(card);
        }

        foreach (var meter in content.Rows)
        {
            Body.Children.Add(Row(meter));
        }
    }

    private void RenderCharts(ToolId tool, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _options.TimeZone).DateTime);

        if (_charts.History.TryGetValue(tool, out var history))
        {
            var rate = new UsageRateCard();
            rate.Show(UsageRateChart.Describe(history.RatePoints, now), _chartText, _format);
            Body.Children.Add(rate);

            var daily = new DailyUsageCard();
            daily.Show(
                history.Days,
                today,
                _settings.DailyChartMode,
                DailyUsageChart.NormalizeRange(_settings.DailyChartDays),
                _chartText,
                _format);
            daily.ModeClicked += () => ChangeDaily(_settings with
            {
                DailyChartMode = _settings.DailyChartMode == DailyChartMode.Trend ? DailyChartMode.Grid : DailyChartMode.Trend,
            });
            daily.RangeClicked += () => ChangeDaily(_settings with
            {
                DailyChartDays = DailyUsageChart.NextRange(_settings.DailyChartDays),
            });
            Body.Children.Add(daily);
        }

        if (tool == ToolId.Claude)
        {
            var tokens = new TokenUsageCard();
            tokens.Show(_tokens.Describe(_charts.ClaudeTokens(), today, _tokenModel), _chartText);
            tokens.ModelClicked += model =>
            {
                _tokenModel = _tokenModel == model ? null : model;
                Render();
            };
            Body.Children.Add(tokens);
        }
    }

    private void ChangeDaily(AppSettings settings)
    {
        Save(settings);
        Render();
    }

    private Grid Row(MeterDisplay meter)
    {
        var row = new Grid { Margin = new Thickness(11, 0, 11, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var value = new TextBlock { Text = meter.SecondaryText ?? meter.Value, Style = (Style)FindResource("BaseText") };
        Grid.SetColumn(value, 1);

        row.Children.Add(new TextBlock { Text = meter.Label, Style = (Style)FindResource("SmallText") });
        row.Children.Add(value);
        return row;
    }

    private void Reposition()
    {
        var anchor = _anchor ?? PinnedPoint() ?? PopoverPlacement.CornerAnchor(ScreenInfo.WorkAreaAt(ScreenInfo.Cursor()));
        var work = ScreenInfo.WorkAreaAt(anchor);
        MaxHeight = PopoverPlacement.MaxHeight(work) + 2 * ShadowMargin;

        var height = ActualHeight - 2 * ShadowMargin;
        var position = Pinned && _settings.PopoverLeft is { } left && _settings.PopoverBottom is { } bottom
            ? PopoverPlacement.Pinned(left, bottom, PanelWidth, height, work)
            : PopoverPlacement.Anchored(anchor, PanelWidth, height, work);

        Left = position.X - ShadowMargin;
        Top = position.Y - ShadowMargin;
    }

    private ScreenPoint? PinnedPoint() =>
        Pinned && _settings.PopoverLeft is { } left && _settings.PopoverBottom is { } bottom
            ? new ScreenPoint(left, bottom - 1)
            : null;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            Reposition();
        }
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (!Pinned)
        {
            return;
        }

        DragMove();
        SavePosition();
    }

    private void OnPinClicked(object sender, RoutedEventArgs e)
    {
        UpdatePinToolTip();
        SavePosition();
    }

    private void UpdatePinToolTip() => Pin.ToolTip = Pinned ? _text.Unpin : _text.Pin;

    private void SavePosition() => Save(_settings with
    {
        PopoverPinned = Pinned,
        PopoverLeft = Left + ShadowMargin,
        PopoverBottom = Top + ActualHeight - ShadowMargin,
    });

    private void Save(AppSettings settings)
    {
        _settings = settings;

        try
        {
            _store.Save(_settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Losing the pinned position or a chart choice must not end the app.
            _log.LogWarning("Settings not saved: {Error}", LogSafety.Describe(exception));
        }
    }
}

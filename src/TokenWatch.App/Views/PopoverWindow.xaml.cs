using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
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

// A switch per tool that holds until the next reset. Muting lives with the notices, hiding with the readout,
// the popover only shows and flips them.
public sealed record ResetSwitch(Func<ToolId, ProviderState, bool> IsOn, Action<ToolId, ProviderState, bool> Set);

public partial class PopoverWindow : Window
{
    private const double PanelWidth = 300;
    private const double ShadowMargin = 24;
    private const double HeadIcon = 14;
    private const double MarkSize = 18;
    private const double DotSize = 6;

    // Below this the press stays a click, so cards and model rows keep working on a pinned popover.
    private const double DragThreshold = 4;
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
    private readonly Dictionary<ToolId, System.Windows.Shapes.Ellipse> _dots = [];
    private readonly ForegroundWatcher _foreground;
    private readonly ResetSwitch _mute;
    private readonly ResetSwitch _hide;

    // Kept across renders: a new card knows its width only after a layout pass and would show an empty plot for a frame.
    private readonly UsageRateCard _rate = new();
    private readonly DailyUsageCard _daily = new();
    private readonly TokenUsageCard _tokenCard = new();
    private readonly Grid _muteRow;
    private readonly ToggleButton _muteSwitch;
    private readonly Grid _hideRow;
    private readonly ToggleButton _hideSwitch;
    private IReadOnlyDictionary<ToolId, ProviderState> _states = new Dictionary<ToolId, ProviderState>();
    private AppSettings _settings;
    private RadioButton? _overviewTab;

    // Null is the overview tab.
    private ToolId? _selected;
    private string? _tokenModel;
    private ScreenPoint? _anchor;
    private ScreenPoint _placedAt;
    private ScreenArea _work;
    private bool _upward;
    private ScreenPoint? _dragFrom;
    private ScreenPoint? _dragStart;
    private bool _dragging;
    private bool _quitting;

    public PopoverWindow(
        DisplayOptions options,
        SettingsStore store,
        TimeProvider clock,
        Action opened,
        ChartSources charts,
        ResetSwitch mute,
        ResetSwitch hide,
        Action openSettings,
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
        _mute = mute;
        _hide = hide;
        _settings = store.Current;
        store.Changed += OnSettingsChanged;

        Mark.Content = Logo.Icon("IconApp", MarkSize);
        Settings.Content = Logo.Icon("IconSettings", HeadIcon);
        Settings.ToolTip = _text.Settings;
        AutomationProperties.SetName(Settings, _text.Settings);
        Settings.Click += (_, _) => openSettings();
        Pin.Content = Logo.Icon("IconPin", HeadIcon);
        Pin.Click += (_, _) => TogglePin();
        ShowPin();
        (_muteRow, _muteSwitch) = SwitchRow(_text.MuteUntilReset, _mute);
        (_hideRow, _hideSwitch) = SwitchRow(_text.HideUntilReset, _hide);

        Panel.PreviewMouseLeftButtonDown += OnDragPress;
        Panel.PreviewMouseMove += OnDragMove;
        Panel.PreviewMouseLeftButtonUp += OnDragEnd;
        // The event bubbles: taking the capture from a child raises it here too, only the panel's own loss counts.
        Panel.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == Panel)
            {
                EndDrag(save: _dragging);
            }
        };

        _daily.ModeClicked += () => ChangeDaily(_settings with
        {
            DailyChartMode = _settings.DailyChartMode == DailyChartMode.Trend ? DailyChartMode.Grid : DailyChartMode.Trend,
        });
        _daily.RangeClicked += () => ChangeDaily(_settings with
        {
            DailyChartDays = DailyUsageChart.NextRange(_settings.DailyChartDays),
        });
        _tokenCard.ModelClicked += model =>
        {
            _tokenModel = _tokenModel == model ? null : model;
            Render();
        };

        // Off the UI thread's hook call stack: the event can arrive while a click is being handled.
        _foreground = new ForegroundWatcher(hwnd => Dispatcher.BeginInvoke(() => OnForeground(hwnd)));
        Closing += (_, e) => e.Cancel = !_quitting;
    }

    // Set in the settings window. Pinned, only the tray icon, the readout or the hotkey close the popover.
    private bool Pinned => _settings.PopoverPinned;

    // The work days change without a restart, the language does not.
    private DisplayOptions Options => _options with { WorkWeek = _settings.WorkWeek(_options.TimeZone) };

    public void Quit()
    {
        _quitting = true;
        _foreground.Dispose();
        Close();
    }

    // With a tool, from the readout: open on its tab, or switch to it when another tab is shown.
    public void Toggle(ScreenPoint? anchor, ToolId? tool = null)
    {
        _log.LogDebug("Popover toggle, visible: {Visible}, may open: {MayOpen}", IsVisible, _toggle.MayOpen());

        if (IsVisible)
        {
            if (tool is { } other && other != _selected && _states.ContainsKey(other))
            {
                SelectTab(other);
            }
            else
            {
                Dismiss();
            }

            return;
        }

        if (_toggle.MayOpen())
        {
            if (tool is { } target && _states.ContainsKey(target))
            {
                SelectTab(target);
            }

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
        Place();
        Show();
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
        RenderDots(now);

        if (_selected is not { } tool)
        {
            RenderOverview(now);
            return;
        }

        if (!_states.TryGetValue(tool, out var state))
        {
            return;
        }

        Status.Visibility = Visibility.Visible;
        Status.Text = UsageDisplay.DescribeStatus(state, Options, now).Text;
        RenderContent(PopoverContent.Describe(state, Options, now));
        RenderCharts(tool, now);
        RenderMute(tool, state);
    }

    private void RenderTabs()
    {
        // Last and checked from the start, a later open keeps the last chosen tab.
        if (_overviewTab is null)
        {
            _overviewTab = Tab(new TextBlock { Text = _text.All }, _text.Overview);
            _overviewTab.Checked += (_, _) => Select(null);
            Tabs.Children.Add(_overviewTab);
            _overviewTab.IsChecked = true;
        }

        // A disabled tool loses its tab, an open one falls back to the overview.
        foreach (var gone in _tabs.Keys.Where(tool => !_states.ContainsKey(tool)).ToList())
        {
            Tabs.Children.Remove(_tabs[gone]);
            _tabs.Remove(gone);
            _dots.Remove(gone);
            if (_selected == gone)
            {
                _overviewTab.IsChecked = true;
            }
        }

        foreach (var tool in _states.Keys.Order().Where(tool => !_tabs.ContainsKey(tool)))
        {
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = DotSize,
                Height = DotSize,
                Margin = new Thickness(0, 1, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(dot);
            label.Children.Add(new TextBlock { Text = tool.ToString(), VerticalAlignment = VerticalAlignment.Center });

            var tab = Tab(label, tool.ToString());
            tab.Checked += (_, _) => Select(tool);
            _tabs[tool] = tab;
            _dots[tool] = dot;

            // Tools keep their order when one comes back.
            var before = _tabs.Keys.Count(other => other < tool);
            Tabs.Children.Insert(before, tab);
        }
    }

    // The tab strip is narrow, so the segments pad less than the settings choices.
    private RadioButton Tab(FrameworkElement content, string name)
    {
        var tab = new RadioButton
        {
            Content = content,
            Style = (Style)FindResource("TabButton"),
            GroupName = "tools",
            ToolTip = name,
            Padding = new Thickness(4, 5, 4, 5),
        };
        AutomationProperties.SetName(tab, name);
        return tab;
    }

    // Each tab carries the status dot of its overview card, so a tool running hot shows from any tab.
    private void RenderDots(DateTimeOffset now)
    {
        var cards = OverviewContent.Describe(_states, Options, now).Cards.ToDictionary(card => card.Tool);
        foreach (var (tool, dot) in _dots)
        {
            dot.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty,
                cards.TryGetValue(tool, out var card) ? OverviewCard.DotKey(card) : "StatusIdle");
        }
    }

    private void ShowPin()
    {
        var label = Pinned ? _text.Unpin : _text.Pin;
        Pin.ToolTip = label;
        AutomationProperties.SetName(Pin, label);
        Pin.SetResourceReference(ForegroundProperty, Pinned ? "Accent" : "SecondaryText");
    }

    // The same switch as in the settings. Pinned while open, it stays where it is now.
    private void TogglePin() => Save(Pinned
        ? _settings with { PopoverPinned = false }
        : _settings with { PopoverPinned = true, PopoverLeft = Left + ShadowMargin, PopoverBottom = PanelBottom() });

    // Checking the tab selects it through its event, unless it is already the checked one.
    private void SelectTab(ToolId tool)
    {
        RenderTabs();
        if (_tabs.TryGetValue(tool, out var tab))
        {
            tab.IsChecked = true;
        }
    }

    private void Select(ToolId? tool)
    {
        _selected = tool;
        Scroller.ScrollToTop();
        Render();
    }

    // Each card has its own status, so the shared status line stays hidden here.
    private void RenderOverview(DateTimeOffset now)
    {
        Status.Visibility = Visibility.Collapsed;
        var overview = OverviewContent.Describe(_states, Options, now);
        Body.Children.Clear();

        if (overview.Recommendation is { } recommendation)
        {
            Body.Children.Add(RecommendationBanner(recommendation));
        }

        foreach (var card in overview.Cards)
        {
            var view = new OverviewCard();
            view.Show(card);
            view.Clicked += () => SelectTab(card.Tool);
            Body.Children.Add(view);
        }
    }

    private Border RecommendationBanner(string text)
    {
        var line = new TextBlock
        {
            Text = text,
            Style = (Style)FindResource("BaseText"),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
        };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Accent");

        var banner = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 8),
            Child = line,
        };
        banner.SetResourceReference(Border.CornerRadiusProperty, "CardRadius");
        banner.SetResourceReference(Border.BackgroundProperty, "CardFill");
        banner.SetResourceReference(Border.BorderBrushProperty, "Accent");
        return banner;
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

        // The first window leads with a large value, the others follow smaller.
        var hero = true;
        foreach (var meter in content.Cards)
        {
            var card = new LimitCard();
            card.Show(meter, hero);
            Body.Children.Add(card);
            hero = false;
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
            _rate.Show(UsageRateChart.Describe(history.RatePoints, now), _chartText, _format);
            Body.Children.Add(_rate);

            _daily.Show(
                history.Days,
                today,
                _settings.DailyChartMode,
                DailyUsageChart.NormalizeRange(_settings.DailyChartDays),
                _settings.WeekStart,
                _chartText,
                _format);
            Body.Children.Add(_daily);
        }

        if (tool == ToolId.Claude)
        {
            _tokenCard.Show(_tokens.Describe(_charts.ClaudeTokens(), today, _tokenModel), _chartText);
            Body.Children.Add(_tokenCard);
        }
    }

    private void RenderMute(ToolId tool, ProviderState state)
    {
        if (!state.IsConfigured || state.Snapshot is null)
        {
            return;
        }

        _muteSwitch.IsChecked = _mute.IsOn(tool, state);
        Body.Children.Add(_muteRow);
        _hideSwitch.IsChecked = _hide.IsOn(tool, state);
        Body.Children.Add(_hideRow);
    }

    private (Grid Row, ToggleButton Switch) SwitchRow(string label, ResetSwitch target)
    {
        var toggle = new ToggleButton { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, label);
        toggle.Click += (_, _) =>
        {
            if (_selected is { } tool && _states.TryGetValue(tool, out var state))
            {
                target.Set(tool, state, toggle.IsChecked == true);
            }
        };
        Grid.SetColumn(toggle, 1);

        var row = new Grid { Margin = new Thickness(11, 2, 11, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("SmallText"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(toggle);
        return (row, toggle);
    }

    // The settings window and the popover share one store, a change from either shows here at once.
    private void OnSettingsChanged(AppSettings settings)
    {
        var pinning = settings.PopoverPinned && !_settings.PopoverPinned;
        _settings = settings;
        ShowPin();
        if (!IsVisible)
        {
            return;
        }

        // Pinned while open, it stays where it is now.
        if (pinning)
        {
            SavePosition();
        }

        Render();
    }

    private void ChangeDaily(AppSettings settings) => Save(settings);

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

    // The window spans the work area and keeps its size while open. Resizing a layered window
    // shows the old content at the new position for a frame, which flickered on every tab change.
    // The panel sits at its fixed edge instead and grows away from it within the same frame.
    private void Place()
    {
        _placedAt = _anchor ?? PinnedPoint() ?? PopoverPlacement.CornerAnchor(ScreenInfo.WorkAreaAt(ScreenInfo.Cursor()));
        _work = ScreenInfo.WorkAreaAt(_placedAt);
        _upward = Pinned || PopoverPlacement.OpensUpward(_placedAt, _work);

        var maxHeight = PopoverPlacement.MaxHeight(_work);
        Top = _work.Top + PopoverPlacement.Margin - ShadowMargin;
        Height = maxHeight + 2 * ShadowMargin;
        Panel.MaxHeight = maxHeight;
        Panel.VerticalAlignment = _upward ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Align();
    }

    // Moves only the panel inside the window. With the current height this changes nothing,
    // except for a pinned panel that has grown past the top of the work area.
    private void Align()
    {
        var height = WantedHeight();
        var position = Pinned && _settings.PopoverLeft is { } left && _settings.PopoverBottom is { } bottom
            ? PopoverPlacement.Pinned(left, bottom, PanelWidth, height, _work)
            : PopoverPlacement.Anchored(_placedAt, PanelWidth, height, _work);

        var edge = _upward ? Top + Height - (position.Y + height) : position.Y - Top;
        if (edge < 0)
        {
            // Dragged so far that the panel left the window.
            Place();
            return;
        }

        var margin = _upward
            ? new Thickness(ShadowMargin, ShadowMargin, ShadowMargin, edge)
            : new Thickness(ShadowMargin, edge, ShadowMargin, ShadowMargin);
        if (Panel.Margin != margin)
        {
            Panel.Margin = margin;
        }

        if (Left != position.X - ShadowMargin)
        {
            Left = position.X - ShadowMargin;
        }
    }

    private ScreenPoint? PinnedPoint() =>
        Pinned && _settings.PopoverLeft is { } left && _settings.PopoverBottom is { } bottom
            ? new ScreenPoint(left, bottom - 1)
            : null;

    // The height the content asks for, at most the work area. ActualHeight does not do: a panel squeezed
    // by its margin measures exactly the room it got, so the clamp never moves its edge and it scrolls instead.
    private double WantedHeight() =>
        Math.Min(Panel.MaxHeight, Panel.ActualHeight - Scroller.ActualHeight + Body.DesiredSize.Height);

    // Also for the body: content that grows inside a squeezed panel does not resize the panel.
    private void OnPanelSized(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            Align();
        }
    }

    // Moves the panel, not the window: the window already spans the work area,
    // and DragMove would not let its top edge leave the screen. Pinned, any spot without a control drags.
    private void OnDragPress(object sender, MouseButtonEventArgs e)
    {
        if (!Pinned || IsControl(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _dragFrom = ScreenInfo.Cursor();
        _dragStart = new ScreenPoint(Left + ShadowMargin, PanelBottom());
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from || _dragStart is not { } start)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag(save: _dragging);
            return;
        }

        var cursor = ScreenInfo.Cursor();
        if (!_dragging)
        {
            if (Math.Abs(cursor.X - from.X) < DragThreshold && Math.Abs(cursor.Y - from.Y) < DragThreshold)
            {
                return;
            }

            _dragging = true;
            _log.LogDebug("Popover drag started, captured: {Captured}", Panel.CaptureMouse());
        }

        var height = WantedHeight();
        var position = PopoverPlacement.Pinned(
            start.X + cursor.X - from.X, start.Y + cursor.Y - from.Y, PanelWidth, height, _work);

        // Kept in memory while dragging, saved once on release.
        _settings = _settings with { PopoverLeft = position.X, PopoverBottom = position.Y + height };
        Align();
    }

    // A drag ends without a click, the card under the cursor must not switch the tab.
    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            e.Handled = true;
        }

        EndDrag(save: _dragging);
    }

    private void EndDrag(bool save)
    {
        var captured = _dragging;
        _dragFrom = null;
        _dragStart = null;
        _dragging = false;

        if (captured)
        {
            Panel.ReleaseMouseCapture();
        }

        if (save)
        {
            Save(_settings);
        }
    }

    // Buttons, switches, tabs and the scroll bar keep the press for themselves.
    private bool IsControl(DependencyObject? source)
    {
        for (var node = source; node is not null && node != Panel; node = TreeParent(node))
        {
            if (node is ButtonBase or ScrollBar or Thumb or TextBoxBase)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? TreeParent(DependencyObject node) =>
        node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);

    private double PanelBottom() => Top + Panel.TranslatePoint(new Point(0, Panel.ActualHeight), this).Y;

    private void SavePosition() => Save(_settings with
    {
        PopoverLeft = Left + ShadowMargin,
        PopoverBottom = PanelBottom(),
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

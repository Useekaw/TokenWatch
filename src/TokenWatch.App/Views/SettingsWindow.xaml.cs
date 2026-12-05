using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using TokenWatch.App.Platform;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.App.Views;

// What the provider pages need: where each sign-in comes from, the store for an own token, and a nudge after a change.
public sealed record SignIns(Func<ToolId, SignInSource> Detect, ICredentialStore Store, Action TokenChanged);

// Every change is saved at once, there is no OK or cancel.
public partial class SettingsWindow : Window
{
    private const double ContentMaxWidth = 600;
    private const double LockedOpacity = 0.6;
    private const uint DwmUseImmersiveDarkMode = 20;

    private readonly SettingsStore _store;
    private readonly SettingsText _text;
    private readonly Action _sendTest;
    private readonly Func<bool> _appsLight;
    private readonly SignIns _signIns;
    private readonly string _version;
    private readonly Func<bool> _autostartBlocked;
    private readonly string _iconFolder;
    private readonly ILogger _log;
    private Func<UIElement>? _shown;

    public SettingsWindow(
        SettingsStore store,
        Language language,
        Action sendTest,
        Func<bool> appsLight,
        SignIns signIns,
        string version,
        Func<bool> autostartBlocked,
        string iconFolder,
        ILogger log)
    {
        InitializeComponent();

        _store = store;
        _text = SettingsText.For(language);
        _sendTest = sendTest;
        _appsLight = appsLight;
        _signIns = signIns;
        _version = version;
        _autostartBlocked = autostartBlocked;
        _iconFolder = iconFolder;
        _log = log;
        Title = $"TokenWatch – {_text.Title}";

        // Later pages only need an entry here.
        AddPage(_text.General, General);
        AddPage(_text.Display, Display);
        AddPage(_text.Notifications, Notifications);
        foreach (var tool in Enum.GetValues<ToolId>())
        {
            AddPage(tool.ToString(), () => Provider(tool));
        }

        ((RadioButton)Navigation.Children[0]).IsChecked = true;

        SourceInitialized += (_, _) => ApplyTheme();
    }

    // The title bar is drawn by Windows and follows only this flag, not the resources.
    public void ApplyTheme()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
        {
            return;
        }

        var dark = _appsLight() ? 0 : 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private void AddPage(string title, Func<UIElement> build)
    {
        var item = new RadioButton { Content = title, Style = (Style)FindResource("NavButton") };
        item.Checked += (_, _) => Show(build);
        Navigation.Children.Add(item);
    }

    private void Show(Func<UIElement> build)
    {
        _shown = build;
        Page.Content = build();
    }

    private void Refresh()
    {
        if (_shown is { } build)
        {
            Page.Content = build();
        }
    }

    private void OnContentSized(object sender, SizeChangedEventArgs e) =>
        Page.Width = Math.Min(ContentMaxWidth, Math.Max(0, e.NewSize.Width - 56));

    private UIElement General()
    {
        var settings = _store.Current;

        return Body(
            _text.General,
            Group(
                Row(_text.Language, _text.LanguageHint, Choice(
                    settings.Language,
                    [(LanguageChoice.System, _text.SystemLanguage), (LanguageChoice.German, "Deutsch"), (LanguageChoice.English, "English")],
                    value => Change(current => current with { Language = value }))),
                Row(_text.Hotkey, _text.HotkeyHint, Switch(
                    settings.HotkeyEnabled,
                    on => Change(current => current with { HotkeyEnabled = on }))),
                Row(_text.WeekStart, _text.WeekStartHint, Choice(
                    settings.WeekStart,
                    [(DayOfWeek.Monday, _text.Monday), (DayOfWeek.Sunday, _text.Sunday)],
                    value => Change(current => current with { WeekStart = value }))),
                Column(_text.WorkDays, Days(settings.WorkDays), hint: _text.WorkDaysHint),
                Row(_text.Pin, _text.PinHint, Switch(
                    settings.PopoverPinned,
                    on => Change(current => current with { PopoverPinned = on })))),
            Group(Row(
                _text.StartWithWindows,
                settings.StartWithWindows && _autostartBlocked() ? _text.StartBlockedHint : _text.StartWithWindowsHint,
                Switch(settings.StartWithWindows, on =>
                {
                    Change(current => current with { StartWithWindows = on });
                    Refresh();
                }))),
            Wrapped($"{_text.Version} {_version}", "SmallText"),
            Spaced(Wrapped(_text.Trademarks, "SmallText")));
    }

    private static TextBlock Spaced(TextBlock text)
    {
        text.Margin = new Thickness(0, 8, 0, 0);
        return text;
    }

    private UIElement Display()
    {
        var settings = _store.Current;
        var on = settings.ReadoutEnabled;

        return Body(
            _text.Display,
            Group(
                Row(_text.ColorScheme, _text.ColorSchemeHint, Choice(
                    settings.ColorScheme,
                    [(ColorScheme.Windows11, _text.Windows11), (ColorScheme.Gruvbox, _text.Gruvbox)],
                    value => Change(current => current with { ColorScheme = value }))),
                Row(_text.Icons, _text.IconsHint(_iconFolder), PushButton(_text.OpenFolder, OpenIconFolder)),
                Row(_text.IconColors, _text.IconColorsHint, Choice(
                    settings.IconColors,
                    [(IconColors.Monochrome, _text.OneColour), (IconColors.Original, _text.Original)],
                    value => Change(current => current with { IconColors = value })))),
            Group(Row(_text.TrayNumbers, _text.TrayNumbersHint, Switch(
                settings.TrayNumbers,
                value => Change(current => current with { TrayNumbers = value })))),
            Group(
                Row(_text.ShowReadout, _text.ShowReadoutHint, Switch(on, value =>
                {
                    Change(current => current with { ReadoutEnabled = value });
                    Refresh();
                })),
                Row(_text.Docked, _text.DockedHint, Switch(
                    settings.ReadoutDocked,
                    value =>
                    {
                        Change(current => current with { ReadoutDocked = value });
                        Refresh();
                    }), on),
                Row(_text.Side, _text.SideHint, Choice(
                    settings.ReadoutSide,
                    [(ReadoutSide.Left, _text.Left), (ReadoutSide.Right, _text.Right)],
                    value => Change(current => current with { ReadoutSide = value })), on && settings.ReadoutDocked)),
            Group(
                Row(_text.FiveHour, _text.FiveHourHint, Switch(
                    settings.ReadoutFiveHour,
                    value => Change(current => current with { ReadoutFiveHour = value })), on),
                Row(_text.Week, _text.WeekHint, Switch(
                    settings.ReadoutWeek,
                    value => Change(current => current with { ReadoutWeek = value })), on),
                Row(_text.Pace, _text.PaceHint, Switch(
                    settings.ReadoutPace,
                    value => Change(current => current with { ReadoutPace = value })), on),
                Row(_text.TimeLeft, _text.TimeLeftHint, Switch(
                    settings.ReadoutTimeLeft,
                    value => Change(current => current with { ReadoutTimeLeft = value })), on),
                Row(_text.ShowRemaining, _text.ShowRemainingHint, Switch(
                    settings.ReadoutShowRemaining,
                    value => Change(current => current with { ReadoutShowRemaining = value })), on)),
            Group(
                Row(_text.Monochrome, _text.MonochromeHint, Switch(
                    settings.ReadoutMonochrome,
                    value => Change(current => current with { ReadoutMonochrome = value })), on),
                Row(_text.TextSize, null, Choice(
                    settings.ReadoutTextSize,
                    [(ReadoutTextSize.Small, _text.Small), (ReadoutTextSize.Normal, _text.Normal), (ReadoutTextSize.Large, _text.Large)],
                    value => Change(current => current with { ReadoutTextSize = value })), on)));
    }

    // Created on demand, so the user finds where the files go.
    private void OpenIconFolder()
    {
        try
        {
            Directory.CreateDirectory(_iconFolder);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _iconFolder }, UseShellExecute = false })?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning("Icon folder not opened: {Error}", LogSafety.Describe(exception));
        }
    }

    // Monday first, as the flags. The last day left stays locked, without one no time would pass.
    private Border Days(WorkDays current)
    {
        var days = new UniformGrid { Rows = 1 };
        var week = new[]
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
            DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
        };
        var normalized = WorkWeek.Normalize(current);
        var last = BitOperations.PopCount((uint)normalized) == 1;

        for (var index = 0; index < week.Length; index++)
        {
            var day = week[index];
            var on = normalized.HasFlag(WorkWeek.FlagOf(day));
            var toggle = new ToggleButton
            {
                Content = _text.ShortDays[index],
                Style = (Style)FindResource("DayButton"),
                IsChecked = on,
            };

            // Disabled would also drop the tooltip, so the locked day stays enabled and ignores the click.
            if (on && last)
            {
                toggle.ToolTip = _text.LastWorkDayHint;
                toggle.Opacity = LockedOpacity;
            }

            AutomationProperties.SetName(toggle, _text.ShortDays[index]);
            toggle.Click += (_, _) =>
            {
                Change(settings => settings with { WorkDays = WorkWeek.Toggle(WorkWeek.Normalize(settings.WorkDays), day, toggle.IsChecked == true) });
                Refresh();
            };
            days.Children.Add(toggle);
        }

        return Themed(
            Themed(new Border { Padding = new Thickness(2), Child = days }, Border.CornerRadiusProperty, "CardRadius"),
            Border.BackgroundProperty,
            "Track");
    }


    private UIElement Notifications()
    {
        var settings = _store.Current;
        var on = settings.NotificationsEnabled;

        return Body(
            _text.Notifications,
            Group(Row(_text.ShowNotifications, null, Switch(on, value =>
            {
                Change(current => current with { NotificationsEnabled = value });
                Refresh();
            }))),
            Group(
                Row(_text.Thresholds, null, Choice(
                    settings.ThresholdMode,
                    [(ThresholdMode.SeventyNinety, _text.SeventyNinety), (ThresholdMode.EveryTen, _text.EveryTen)],
                    value => Change(current => current with { ThresholdMode = value })), on),
                Row(_text.ResetNotice, _text.ResetNoticeHint, Switch(
                    settings.ResetNotice,
                    value => Change(current => current with { ResetNotice = value })), on),
                Row(_text.UnderUse, _text.UnderUseHint, Switch(
                    settings.UnderUseNotice,
                    value => Change(current => current with { UnderUseNotice = value })), on)),
            Group(Row(_text.TestNotice, _text.TestNoticeHint, PushButton(_text.SendTest, _sendTest))));
    }

    private UIElement Provider(ToolId tool)
    {
        var settings = _store.Current;
        var enabled = settings.IsEnabled(tool);

        // The last active tool cannot be switched off, the app would lose its tray icon.
        var last = enabled && Enum.GetValues<ToolId>().Count(settings.IsEnabled) == 1;
        var groups = new List<UIElement>
        {
            Group(
                Row(_text.Enabled, last ? _text.LastEnabledHint : _text.EnabledHint, Switch(enabled, value =>
                {
                    Change(current => current.WithEnabled(tool, value));
                    Refresh();
                }), !last),
                Row(_text.SignIn, _text.Source(_signIns.Detect(tool)), new Border())),
        };

        if (tool == ToolId.Copilot)
        {
            groups.Add(OwnToken());
        }

        return Body(tool.ToString(), [.. groups]);
    }

    private Border OwnToken()
    {
        var stored = StoredToken();
        var entry = new PasswordBox
        {
            Width = 220,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 4, 6, 4),
            BorderThickness = new Thickness(1),
        };
        Themed(entry, Control.BackgroundProperty, "Track");
        Themed(entry, Control.ForegroundProperty, "PrimaryText");
        Themed(entry, Control.BorderBrushProperty, "CardStroke");
        Themed(entry, PasswordBox.CaretBrushProperty, "PrimaryText");
        AutomationProperties.SetName(entry, _text.OwnToken);
        var status = Wrapped(stored ? _text.TokenStored : _text.TokenNotStored, "SmallText");
        status.Margin = new Thickness(0, 0, 0, 11);

        var save = PushButton(_text.SaveToken, () =>
        {
            var token = entry.Password.Trim();
            entry.Clear();
            if (token.Length == 0)
            {
                return;
            }

            if (ChangeToken(store => store.Write(CredentialKeys.CopilotToken, token)))
            {
                Refresh();
            }
            else
            {
                status.Text = _text.TokenNotSaved;
            }
        });
        save.Margin = new Thickness(8, 0, 0, 0);

        var input = new StackPanel { Orientation = Orientation.Horizontal };
        input.Children.Add(entry);
        input.Children.Add(save);

        var rows = new List<UIElement> { Row(_text.OwnToken, _text.OwnTokenHint, input), status };
        if (stored)
        {
            rows.Add(Row(_text.RemoveToken, null, PushButton(_text.RemoveToken, () =>
            {
                ChangeToken(store => store.Delete(CredentialKeys.CopilotToken));
                Refresh();
            })));
        }

        return Group([.. rows]);
    }

    private bool StoredToken()
    {
        try
        {
            return !string.IsNullOrWhiteSpace(_signIns.Store.Read(CredentialKeys.CopilotToken));
        }
        catch (Exception exception)
        {
            _log.LogWarning("Credential store not readable: {Error}", exception.GetType().Name);
            return false;
        }
    }

    // Only the type is logged, a message of the store could quote the target.
    private bool ChangeToken(Action<ICredentialStore> change)
    {
        try
        {
            change(_signIns.Store);
            _log.LogInformation("Own Copilot token changed");
            _signIns.TokenChanged();
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning("Own Copilot token not changed: {Error}", exception.GetType().Name);
            return false;
        }
    }

    private void Change(Func<AppSettings, AppSettings> change)
    {
        try
        {
            _store.Save(change(_store.Current));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The change still holds until the app quits.
            _log.LogWarning("Settings not saved: {Error}", LogSafety.Describe(exception));
        }
    }

    private StackPanel Body(string title, params UIElement[] groups)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)FindResource("BaseText"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 16),
        });

        foreach (var group in groups)
        {
            body.Children.Add(group);
        }

        return body;
    }

    private Border Group(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (var index = 0; index < rows.Length; index++)
        {
            if (index > 0)
            {
                stack.Children.Add(Themed(new Border { Height = 1 }, Border.BackgroundProperty, "CardStroke"));
            }

            stack.Children.Add(rows[index]);
        }

        var group = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 0, 16),
            Child = stack,
        };
        Themed(group, Border.BackgroundProperty, "CardFill");
        Themed(group, Border.CornerRadiusProperty, "CardRadius");
        return Themed(group, Border.BorderBrushProperty, "CardStroke");
    }

    private Grid Row(string label, string? hint, FrameworkElement control, bool enabled = true)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Wrapped(label, "BaseText"));
        if (hint is not null)
        {
            var small = Wrapped(hint, "SmallText");
            small.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(small);
        }

        AutomationProperties.SetName(control, label);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(control, 1);

        var row = new Grid { Margin = new Thickness(0, 11, 0, 11), IsEnabled = enabled, Opacity = enabled ? 1 : 0.5 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(text);
        row.Children.Add(control);
        return row;
    }

    // Label above, for a control too wide to sit next to it.
    private StackPanel Column(string label, FrameworkElement control, bool enabled = true, string? hint = null)
    {
        AutomationProperties.SetName(control, label);
        control.Margin = new Thickness(0, 8, 0, 0);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;

        var column = new StackPanel { Margin = new Thickness(0, 11, 0, 11), IsEnabled = enabled, Opacity = enabled ? 1 : 0.5 };
        column.Children.Add(Wrapped(label, "BaseText"));
        if (hint is not null)
        {
            var small = Wrapped(hint, "SmallText");
            small.Margin = new Thickness(0, 2, 0, 0);
            column.Children.Add(small);
        }

        column.Children.Add(control);
        return column;
    }

    // Follows a theme change like DynamicResource in XAML.
    private static T Themed<T>(T element, DependencyProperty property, string key)
        where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    private TextBlock Wrapped(string text, string style) => new()
    {
        Text = text,
        Style = (Style)FindResource(style),
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.None,
    };

    private ToggleButton Switch(bool on, Action<bool> changed)
    {
        var toggle = new ToggleButton { Style = (Style)FindResource("Switch"), IsChecked = on };
        toggle.Click += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    private Border Choice<T>(T current, IReadOnlyList<(T Value, string Text)> options, Action<T> changed, int columns = 0)
        where T : struct, Enum
    {
        // Radio buttons in one panel form a group of their own.
        var segments = columns > 0 ? new UniformGrid { Columns = columns } : new UniformGrid { Rows = 1 };
        foreach (var (value, text) in options)
        {
            var segment = new RadioButton
            {
                Content = text,
                Style = (Style)FindResource("TabButton"),
                IsChecked = EqualityComparer<T>.Default.Equals(value, current),
            };
            AutomationProperties.SetName(segment, text);
            segment.Checked += (_, _) => changed(value);
            segments.Children.Add(segment);
        }

        return Themed(
            Themed(new Border { Padding = new Thickness(2), Child = segments }, Border.CornerRadiusProperty, "CardRadius"),
            Border.BackgroundProperty,
            "Track");
    }

    private Button PushButton(string text, Action clicked)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("PushButton") };
        button.Click += (_, _) => clicked();
        return button;
    }
}

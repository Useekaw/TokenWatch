using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using TokenWatch.App.Platform;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;

namespace TokenWatch.App.Tray;

// Docked is null while the readout is off, the menu then has no dock entry.
internal sealed class TrayHost(
    ShellText text,
    string exePath,
    Action open,
    Action openSettings,
    Func<bool?> docked,
    Action toggleDock,
    Action quit) : IDisposable
{
    private readonly Dictionary<ToolId, TaskbarIcon> _icons = [];
    private TaskbarIcon? _app;
    private (bool Warning, double Scale)? _appLook;
    private readonly Dictionary<ToolId, IconLook> _looks = [];

    // The program icon comes first, so it is also the first one Windows sees after a start.
    public void Show(AppIconModel app, IReadOnlyList<TrayIconModel> models, bool taskbarIsLight)
    {
        _app ??= Create(TrayIconIds.App(exePath));
        _app.ToolTipText = app.ToolTip;
        // Drawn again only when the warning or the scale changes, the image itself never does.
        var look = (app.ShowsWarning, ScreenInfo.Scale);
        if (_appLook != look)
        {
            using var appImage = TrayIconRenderer.RenderApp(app.ShowsWarning);
            _app.UpdateIcon(appImage);
            _appLook = look;
        }

        foreach (var gone in _icons.Keys.Except(models.Select(model => model.Tool)).ToList())
        {
            _icons[gone].Dispose();
            _icons.Remove(gone);
            _looks.Remove(gone);
        }

        foreach (var model in models)
        {
            if (!_icons.TryGetValue(model.Tool, out var icon))
            {
                icon = Create(TrayIconIds.For(exePath, model.Tool));
                _icons[model.Tool] = icon;
            }

            icon.ToolTipText = model.ToolTip;

            // Shown again every half minute, drawn again only when something visible changed.
            var drawn = new IconLook(model.Text, model.Danger, model.Pace, model.ShowsWarning, taskbarIsLight, ScreenInfo.Scale);
            if (_looks.GetValueOrDefault(model.Tool) != drawn)
            {
                using var image = TrayIconRenderer.Render(model, taskbarIsLight);
                icon.UpdateIcon(image);
                _looks[model.Tool] = drawn;
            }
        }
    }

    // Windows 11 shows the balloon of a tray icon as a toast. Every notice goes through the program icon,
    // which is always there.
    public bool Notify(Notice notice)
    {
        if (_app is not { } icon)
        {
            return false;
        }

        icon.ShowNotification(
            notice.Title,
            notice.Body,
            respectQuietTime: notice.Kind != NoticeKind.Test);
        return true;
    }

    // The same menu at the cursor, for a right click on the readout. The readout never takes the focus,
    // so the menu would neither see Esc nor a click elsewhere. It takes the foreground itself, as the tray menu
    // does through H.NotifyIcon, and closes when any other window takes it.
    public void ShowMenu()
    {
        var menu = Menu();
        menu.Placement = PlacementMode.MousePoint;
        ForegroundWatcher? watcher = null;
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is not HwndSource source)
            {
                return;
            }

            var popup = source.Handle;
            NativeMethods.SetForegroundWindow(popup);
            menu.Focus();
            Keyboard.Focus(menu);
            watcher = new ForegroundWatcher(hwnd => menu.Dispatcher.BeginInvoke(() =>
            {
                if (hwnd != 0 && hwnd != popup)
                {
                    menu.IsOpen = false;
                }
            }));
        };
        menu.Closed += (_, _) =>
        {
            watcher?.Dispose();
            watcher = null;
        };
        menu.IsOpen = true;
    }

    // A closed menu is outside any window tree, so a theme change does not reach it.
    public void RebuildMenus()
    {
        foreach (var icon in _icons.Values.Append(_app).OfType<TaskbarIcon>())
        {
            icon.ContextMenu = Menu();
        }
    }

    public void Dispose()
    {
        foreach (var icon in _icons.Values)
        {
            icon.Dispose();
        }

        _icons.Clear();
        _looks.Clear();
        _app?.Dispose();
        _app = null;
    }

    // Everything the renderer draws from, the tooltip is not part of the image.
    private sealed record IconLook(string Text, DangerLevel Danger, PaceDirection Pace, bool ShowsWarning, bool TaskbarIsLight, double Scale);

    private TaskbarIcon Create(Guid id)
    {
        var icon = new TaskbarIcon
        {
            // The tray identifies icons by this id, stable ids keep their place across starts.
            Id = id,
            NoLeftClickDelay = true,
            ContextMenu = Menu(),
        };
        icon.TrayLeftMouseUp += (_, _) => open();
        icon.ForceCreate(enablesEfficiencyMode: false);
        return icon;
    }

    private ContextMenu Menu()
    {
        var openItem = new MenuItem { Header = text.Open };
        openItem.Click += (_, _) => open();

        var settingsItem = new MenuItem { Header = text.Settings };
        settingsItem.Click += (_, _) => openSettings();

        var dockItem = new MenuItem();
        dockItem.Click += (_, _) => toggleDock();

        var quitItem = new MenuItem { Header = text.Quit };
        quitItem.Click += (_, _) => quit();

        var menu = new ContextMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(dockItem);

        // Menus are built ahead, the readout state counts when one opens.
        menu.Opened += (_, _) =>
        {
            var state = docked();
            dockItem.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
            dockItem.Header = state == true ? text.Undock : text.Dock;
        };
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);
        return menu;
    }
}

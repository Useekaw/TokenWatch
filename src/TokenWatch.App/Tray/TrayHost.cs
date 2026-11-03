using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;

namespace TokenWatch.App.Tray;

internal sealed class TrayHost(ShellText text, Action open, Action openSettings, Action quit) : IDisposable
{
    private readonly Dictionary<ToolId, TaskbarIcon> _icons = [];

    public void Show(IReadOnlyList<TrayIconModel> models, bool taskbarIsLight)
    {
        foreach (var gone in _icons.Keys.Except(models.Select(model => model.Tool)).ToList())
        {
            _icons[gone].Dispose();
            _icons.Remove(gone);
        }

        foreach (var model in models)
        {
            if (!_icons.TryGetValue(model.Tool, out var icon))
            {
                icon = Create(model.Tool);
                _icons[model.Tool] = icon;
            }

            icon.ToolTipText = model.ToolTip;
            using var image = TrayIconRenderer.Render(model, taskbarIsLight);
            icon.UpdateIcon(image);
        }
    }

    // Windows 11 shows the balloon of a tray icon as a toast. Every notice goes through the first icon,
    // so one tool does not depend on which icons are visible.
    public bool Notify(Notice notice)
    {
        if (_icons.OrderBy(pair => pair.Key).Select(pair => pair.Value).FirstOrDefault() is not { } icon)
        {
            return false;
        }

        icon.ShowNotification(
            notice.Title,
            notice.Body,
            respectQuietTime: notice.Kind != NoticeKind.Test);
        return true;
    }

    // The same menu at the cursor, for a right click on the readout.
    public void ShowMenu()
    {
        var menu = Menu();
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // A closed menu is outside any window tree, so a theme change does not reach it.
    public void RebuildMenus()
    {
        foreach (var icon in _icons.Values)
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
    }

    private TaskbarIcon Create(ToolId tool)
    {
        var icon = new TaskbarIcon
        {
            // The tray identifies icons by this id, stable ids keep their place across starts.
            Id = IconId(tool),
            NoLeftClickDelay = true,
            ContextMenu = Menu(),
        };
        icon.TrayLeftMouseUp += (_, _) => open();
        icon.ForceCreate(enablesEfficiencyMode: false);
        return icon;
    }

    private static Guid IconId(ToolId tool) => tool switch
    {
        ToolId.Claude => new Guid("6f0f2c1e-7f0a-4e55-9d3b-0a4f5c1d1a01"),
        ToolId.Codex => new Guid("6f0f2c1e-7f0a-4e55-9d3b-0a4f5c1d1a02"),
        _ => new Guid("6f0f2c1e-7f0a-4e55-9d3b-0a4f5c1d1a03"),
    };

    private ContextMenu Menu()
    {
        var openItem = new MenuItem { Header = text.Open };
        openItem.Click += (_, _) => open();

        var settingsItem = new MenuItem { Header = text.Settings };
        settingsItem.Click += (_, _) => openSettings();

        var quitItem = new MenuItem { Header = text.Quit };
        quitItem.Click += (_, _) => quit();

        var menu = new ContextMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);
        return menu;
    }
}

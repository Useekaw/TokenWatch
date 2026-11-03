using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TokenWatch.App.Platform;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.App.Views;

// Owns the readout window and builds a new one whenever the old one cannot stay:
// a child of the taskbar dies with Explorer, and after a scale change it may no longer draw.
internal sealed class ReadoutHost : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);

    private readonly Action<ToolId> _clicked;
    private readonly Action _menu;
    private readonly Action<double, double> _moved;
    private readonly ILogger _log;
    private readonly DispatcherTimer _check;

    private ReadoutWindow? _window;
    private ReadoutModel _model = new([], 0);
    private ReadoutLook? _look;
    private AppSettings? _settings;
    private nint _bar;
    private uint _barDpi;
    private bool _positioned;
    private PixelRect? _place;

    public ReadoutHost(Action<ToolId> clicked, Action menu, Action<double, double> moved, ILogger log)
    {
        _clicked = clicked;
        _menu = menu;
        _moved = moved;
        _log = log;
        _check = new DispatcherTimer { Interval = CheckInterval };
        _check.Tick += (_, _) => Check();
        _check.Start();
    }

    public void Show(ReadoutModel model, AppSettings settings, bool taskbarIsLight)
    {
        var look = new ReadoutLook(
            settings.ReadoutDocked,
            taskbarIsLight,
            settings.ReadoutMonochrome,
            settings.ReadoutCompact,
            settings.ReadoutUltraCompact,
            settings.ReadoutTextSize);

        var placementChanged = _settings is not { } old
            || old.ReadoutEnabled != settings.ReadoutEnabled
            || old.ReadoutDocked != settings.ReadoutDocked;
        _model = model;
        _look = look;
        _settings = settings;

        if (placementChanged)
        {
            Close();
        }

        if (!settings.ReadoutEnabled)
        {
            return;
        }

        if (_window is null)
        {
            Create();
            return;
        }

        _window.Render(model, look);
        Place();
    }

    public void Dispose()
    {
        _check.Stop();
        Close();
    }

    private void Create()
    {
        if (_settings is not { } settings || _look is not { } look)
        {
            return;
        }

        if (settings.ReadoutDocked)
        {
            if (Taskbar.Find() is not { } bar)
            {
                // Explorer is not running, the next check tries again.
                return;
            }

            _bar = bar;
            _barDpi = Taskbar.DpiOf(bar);
        }

        var window = new ReadoutWindow(settings.ReadoutDocked);
        window.SegmentClicked += tool => _clicked(tool);
        window.MenuRequested += () => _menu();
        window.Dragged += () => _moved(window.Left, window.Top);
        window.Render(_model, look);

        if (settings.ReadoutDocked)
        {
            // Off screen until placed, the first frame would show at the old popup position otherwise.
            window.Left = -32000;
            window.Top = -32000;
            window.Width = 1;
            window.Height = 1;
            var attached = Taskbar.Attach(window.Handle, _bar);
            _log.LogInformation("Readout docked: {Attached}, taskbar dpi {Dpi}", attached, _barDpi);
            if (!attached)
            {
                window.Close();
                return;
            }
        }
        else
        {
            // Shown off screen first: the saved position is clamped with the real size.
            window.Left = -32000;
            window.Top = -32000;
            Taskbar.MakeTool(window.Handle);
            _log.LogInformation("Readout floating");
        }

        _window = window;
        _positioned = false;
        _place = null;
        window.Show();
        Place();
    }

    private void Close()
    {
        if (_window is not { } window)
        {
            return;
        }

        _window = null;

        // A child of a taskbar that is already gone has no window left to close.
        if (NativeMethods.IsWindow(window.Handle))
        {
            window.Close();
        }
    }

    private void Check()
    {
        if (_settings is not { ReadoutEnabled: true } settings)
        {
            return;
        }

        if (_window is null)
        {
            Create();
            return;
        }

        if (!settings.ReadoutDocked)
        {
            return;
        }

        if (!Taskbar.IsAttached(_window.Handle, _bar))
        {
            _log.LogInformation("Taskbar gone, readout recreated");
            _window = null;
            Create();
            return;
        }

        if (Taskbar.DpiOf(_bar) != _barDpi)
        {
            _log.LogInformation("Taskbar scale changed, readout recreated");
            Close();
            Create();
            return;
        }

        Place();
    }

    private void Place()
    {
        if (_window is not { } window || _settings is not { } settings)
        {
            return;
        }

        if (!settings.ReadoutDocked)
        {
            PlaceFloating(window, settings);
            return;
        }

        var layout = Taskbar.Layout(_bar);
        var scale = Taskbar.ScaleOf(_bar);
        var width = (int)Math.Ceiling(window.ContentWidth * scale);
        var place = window.IsEmpty || layout is not { } bar
            ? null
            : ReadoutPlacement.Docked(bar.Bar, bar.Notify, width, scale);
        if (place != _place)
        {
            _log.LogDebug("Readout placed at {Place}", place?.ToString() ?? "nothing");
            _place = place;
        }

        Taskbar.Place(window.Handle, place, width, layout?.Bar.Height ?? 1);
    }

    private void PlaceFloating(ReadoutWindow window, AppSettings settings)
    {
        if (window.IsEmpty)
        {
            window.Hide();
            return;
        }

        window.Show();
        window.UpdateLayout();

        // The saved position counts once, later only the current one is kept inside the work area.
        var left = _positioned ? window.Left : settings.ReadoutLeft;
        var top = _positioned ? window.Top : settings.ReadoutTop;
        var position = ReadoutPlacement.Floating(
            left,
            top,
            window.ActualWidth,
            window.ActualHeight,
            ScreenInfo.WorkAreaAt(new ScreenPoint(left ?? window.Left, top ?? window.Top)));
        window.Left = position.X;
        window.Top = position.Y;
        _positioned = true;
    }
}

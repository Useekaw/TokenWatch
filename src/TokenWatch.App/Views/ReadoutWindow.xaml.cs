using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TokenWatch.App.Platform;
using TokenWatch.App.Theme;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

public sealed record ReadoutLook(
    bool Docked,
    bool TaskbarIsLight,
    bool Monochrome,
    ReadoutTextSize Size,
    ColorScheme Scheme,
    IconColors Icons);

// One window per placement: docked it becomes a child of the taskbar, floating it is a small topmost tool window.
// Colours follow the taskbar theme like the tray icons, in the tones of the colour scheme.
public partial class ReadoutWindow : Window
{
    // The mark sits a little larger than the text, icons have margins of their own.
    private const double LogoGrow = 4;
    private const double WindowGap = 5;

    // Alpha 1: invisible, but a layered window takes clicks only where a pixel is not fully transparent.
    private static readonly Brush HitArea = Frozen(0x01, 0x00, 0x00, 0x00);

    private static readonly FontFamily Face = new("Segoe UI Variable Text, Segoe UI");

    private readonly bool _docked;
    private Point? _pressedAt;
    private ToolId? _pressedTool;
    private nint _handle;

    public ReadoutWindow(bool docked)
    {
        InitializeComponent();

        _docked = docked;
        Topmost = !docked;
        SizeToContent = docked ? SizeToContent.Manual : SizeToContent.WidthAndHeight;
        Frame.VerticalAlignment = docked ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        Frame.HorizontalAlignment = HorizontalAlignment.Left;

        SourceInitialized += (_, _) => HwndSource.FromHwnd(Handle)?.AddHook(OnMessage);
        Frame.MouseLeftButtonDown += OnPressed;
        Frame.MouseMove += OnMoved;
        Frame.MouseLeftButtonUp += OnReleased;
        Frame.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            MenuRequested?.Invoke();
        };
    }

    public event Action<ToolId>? SegmentClicked;

    public event Action? MenuRequested;

    public event Action? Dragged;

    // Kept once created: when Explorer ends, the taskbar takes this window with it,
    // and WPF refuses to hand out a handle for a window that is gone.
    public nint Handle => _handle == 0 ? _handle = new WindowInteropHelper(this).EnsureHandle() : _handle;

    public bool IsEmpty => Segments.Children.Count == 0;

    // In device independent units at the window's own scale.
    public double ContentWidth
    {
        get
        {
            Frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Frame.DesiredSize.Width;
        }
    }

    public void Render(ReadoutModel model, ReadoutLook look)
    {
        var size = FontSizeOf(look.Size);
        var palette = ReadoutPalette.For(look.Scheme, look.TaskbarIsLight);

        Frame.Background = _docked ? HitArea : palette.Floating;
        Frame.BorderBrush = _docked ? null : palette.Stroke;
        Frame.BorderThickness = new Thickness(_docked ? 0 : 1);
        Frame.CornerRadius = new CornerRadius(_docked ? 0 : 8);
        Frame.Padding = new Thickness(_docked ? 0 : 2);

        Segments.Children.Clear();
        foreach (var segment in model.Segments)
        {
            Segments.Children.Add(Segment(segment, look, size, palette));
        }

        if (model.Overflow > 0)
        {
            Segments.Children.Add(new TextBlock
            {
                Text = $"+{model.Overflow}",
                FontFamily = Face,
                FontSize = size - 1,
                Foreground = palette.Secondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 6, 0),
            });
        }
    }

    private static double FontSizeOf(ReadoutTextSize size) => size switch
    {
        ReadoutTextSize.Small => 11,
        ReadoutTextSize.Large => 14,
        _ => 12.5,
    };

    private static SolidColorBrush Frozen(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static Brush ToneBrush(ReadoutTone tone, ReadoutPalette palette) => tone switch
    {
        ReadoutTone.Idle => palette.Idle,
        ReadoutTone.Caution => palette.Caution,
        ReadoutTone.Alert => palette.Alert,
        _ => palette.Text,
    };

    private Border Segment(
        ReadoutSegment segment,
        ReadoutLook look,
        double size,
        ReadoutPalette palette)
    {
        var secondary = palette.Secondary;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = Logo.Of(segment.Tool, size + LogoGrow, secondary);
        logo.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(logo);

        var first = true;
        foreach (var value in segment.Values)
        {
            // A middle dot keeps the windows of one tool apart.
            if (!first)
            {
                row.Children.Add(Text("·", size, secondary, FontWeights.Normal, new Thickness(WindowGap, 0, 0, 0)));
            }

            var tone = ToneBrush(ReadoutDisplay.ToneOf(value.Danger, look.Monochrome), palette);
            row.Children.Add(Text(value.Value, size, tone, FontWeights.SemiBold, new Thickness(first ? 5 : WindowGap, 0, 0, 0)));
            first = false;

            if (value.Pace is { } pace)
            {
                var paceBrush = look.Monochrome
                    ? secondary
                    : value.Direction switch
                    {
                        PaceDirection.Over => palette.Caution,
                        PaceDirection.Under => palette.Under,
                        _ => secondary,
                    };
                row.Children.Add(Text(pace, size - 1.5, paceBrush, FontWeights.Normal, new Thickness(4, 0, 0, 0)));
            }

            if (value.TimeLeft is { } left)
            {
                row.Children.Add(Text(left, size - 1.5, secondary, FontWeights.Normal, new Thickness(4, 0, 0, 0)));
            }
        }

        var border = new Border
        {
            Child = row,
            Padding = new Thickness(7, 3, 7, 3),
            CornerRadius = new CornerRadius(5),
            Background = HitArea,
            VerticalAlignment = VerticalAlignment.Stretch,
            Tag = segment.Tool,
            ToolTip = segment.Tool.ToString(),
        };
        border.MouseEnter += (_, _) => border.Background = palette.Hover;
        border.MouseLeave += (_, _) => border.Background = HitArea;
        return border;
    }

    private static TextBlock Text(string value, double size, Brush brush, FontWeight weight, Thickness margin) => new()
    {
        Text = value,
        FontFamily = Face,
        FontSize = size,
        FontWeight = weight,
        Foreground = brush,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = margin,
    };

    // The segment under the press decides the click. Floating, the frame captures the mouse,
    // so a fast drag that leaves the small window still arrives here.
    private void OnPressed(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        _pressedTool = ToolAt(e.OriginalSource as DependencyObject);
        if (!_docked)
        {
            Frame.CaptureMouse();
        }
    }

    private void OnReleased(object sender, MouseButtonEventArgs e)
    {
        var tool = _pressedAt is null ? null : _pressedTool;
        _pressedAt = null;
        _pressedTool = null;
        Frame.ReleaseMouseCapture();

        if (tool is { } clicked)
        {
            e.Handled = true;
            SegmentClicked?.Invoke(clicked);
        }
    }

    private static ToolId? ToolAt(DependencyObject? element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is Border { Tag: ToolId tool })
            {
                return tool;
            }
        }

        return null;
    }

    // Floating only: a press that moves becomes a drag, a press that stays is a click.
    private void OnMoved(object sender, MouseEventArgs e)
    {
        if (_docked || _pressedAt is not { } from || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var delta = e.GetPosition(this) - from;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _pressedAt = null;
        _pressedTool = null;
        Frame.ReleaseMouseCapture();
        DragMove();
        Dragged?.Invoke();
    }

    // A click must not activate the taskbar or this window, otherwise the open popover would lose the foreground and close.
    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WmMouseActivate)
        {
            handled = true;
            return NativeMethods.MaNoActivate;
        }

        return 0;
    }
}

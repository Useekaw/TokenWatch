using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Theme;

// Follows Windows for light or dark. Apps and taskbar are separate settings: the popover uses one, the tray icon the other.
// The colour scheme picks the palette, one dictionary per scheme and brightness, see Theme/*.xaml.
internal sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";

    // The design's accent, when Windows names none.
    private static readonly Color FallbackAccent = Color.FromRgb(0x0A, 0x84, 0xFF);

    private readonly Application _app;
    private ColorScheme _scheme;
    private bool? _appsLight;
    private bool? _taskbarLight;
    private Color? _accent;

    public ThemeManager(Application app, ColorScheme scheme)
    {
        _app = app;
        _scheme = scheme;
        Refresh();
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    public event Action? Changed;

    public bool TaskbarIsLight => _taskbarLight ?? false;

    public bool AppsAreLight => _appsLight ?? false;

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    public void SetScheme(ColorScheme scheme)
    {
        if (scheme == _scheme)
        {
            return;
        }

        _scheme = scheme;
        ApplyPalette(AppsAreLight);
        Changed?.Invoke();
    }

    private static bool ReadLight(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(name) is int value && value != 0;
    }

    // Stored as ABGR. The Settings app writes the menu colour, older setups only the DWM one.
    private static Color ReadAccent()
    {
        using var accent = Registry.CurrentUser.OpenSubKey(AccentKey);
        using var dwm = Registry.CurrentUser.OpenSubKey(DwmKey);
        if ((accent?.GetValue("AccentColorMenu") ?? dwm?.GetValue("AccentColor")) is not int abgr)
        {
            return FallbackAccent;
        }

        return Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && Refresh())
        {
            Changed?.Invoke();
        }
    }

    // Text on the accent: dark on light accents, as Windows does on its own toggles.
    private void ApplyAccent(Color accent)
    {
        var luminance = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
        _app.Resources["SystemAccent"] = Frozen(accent);
        _app.Resources["OnSystemAccent"] = Frozen(luminance > 0.6 ? Colors.Black : Colors.White);
    }

    // Replaced as a whole, a new Source on the loaded dictionary does not reach DynamicResource.
    private void ApplyPalette(bool light) =>
        _app.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"Theme/{_scheme}{(light ? "Light" : "Dark")}.xaml", UriKind.Relative),
        };

    private bool Refresh()
    {
        var apps = ReadLight("AppsUseLightTheme");
        var taskbar = ReadLight("SystemUsesLightTheme");
        var accent = ReadAccent();
        if (accent != _accent)
        {
            ApplyAccent(accent);
            _accent = accent;
        }

        if (apps == _appsLight && taskbar == _taskbarLight)
        {
            return false;
        }

        if (apps != _appsLight)
        {
            ApplyPalette(apps);
        }

        _appsLight = apps;
        _taskbarLight = taskbar;
        return true;
    }
}

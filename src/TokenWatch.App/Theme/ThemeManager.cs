using System.Windows;
using Microsoft.Win32;

namespace TokenWatch.App.Theme;

// Follows Windows. Apps and taskbar are separate settings: the popover uses one, the tray icon the other.
internal sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly Application _app;
    private bool? _appsLight;
    private bool? _taskbarLight;

    public ThemeManager(Application app)
    {
        _app = app;
        Refresh();
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    public event Action? Changed;

    public bool TaskbarIsLight => _taskbarLight ?? false;

    public bool AppsAreLight => _appsLight ?? false;

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    private static bool ReadLight(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(name) is int value && value != 0;
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && Refresh())
        {
            Changed?.Invoke();
        }
    }

    private bool Refresh()
    {
        var apps = ReadLight("AppsUseLightTheme");
        var taskbar = ReadLight("SystemUsesLightTheme");
        if (apps == _appsLight && taskbar == _taskbarLight)
        {
            return false;
        }

        if (apps != _appsLight)
        {
            // Replaced as a whole, a new Source on the loaded dictionary does not reach DynamicResource.
            _app.Resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = new Uri(apps ? "Theme/Light.xaml" : "Theme/Dark.xaml", UriKind.Relative),
            };
        }

        _appsLight = apps;
        _taskbarLight = taskbar;
        return true;
    }
}

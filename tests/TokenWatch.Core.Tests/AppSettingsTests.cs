using System.Globalization;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class AppSettingsTests : IDisposable
{
    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    [Fact]
    public void Missing_file_gives_the_defaults() =>
        Assert.Equal(new AppSettings(), new SettingsStore(_paths).Load());

    [Fact]
    public void Defaults_are_not_pinned() =>
        Assert.False(new AppSettings().PopoverPinned);

    [Fact]
    public void Survives_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { PopoverPinned = true, PopoverLeft = 12.5, PopoverBottom = 800 };

        store.Save(settings);

        Assert.Equal(settings, store.Load());
    }

    [Fact]
    public void Unreadable_file_is_not_overwritten_but_the_change_holds()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Settings, "{ \"PopoverPinned\": true }");
        File.SetUnixFileMode(_paths.Settings, UnixFileMode.None);
        var store = new SettingsStore(_paths);
        AppSettings? seen = null;
        store.Changed += settings => seen = settings;
        var changed = new AppSettings { HotkeyEnabled = true };

        Assert.Equal(new AppSettings(), store.Current);
        store.Save(changed);

        Assert.Equal(changed, store.Current);
        Assert.Equal(changed, seen);
        File.SetUnixFileMode(_paths.Settings, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal("{ \"PopoverPinned\": true }", File.ReadAllText(_paths.Settings));
    }

    [Fact]
    public void Broken_file_gives_the_defaults_and_keeps_a_copy()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Settings, "{ broken");

        Assert.Equal(new AppSettings(), new SettingsStore(_paths).Load());
        Assert.True(File.Exists(_paths.Settings + ".corrupt"));
    }

    [Fact]
    public void Fake_data_lives_below_the_real_root_in_its_own_folder()
    {
        var fake = _paths.ForFake();

        Assert.Equal(Path.Combine(_paths.Root, "fake"), fake.Root);
        Assert.NotEqual(_paths.Snapshots, fake.Snapshots);
        Assert.NotEqual(_paths.Settings, fake.Settings);
        Assert.NotEqual(_paths.LogFile, fake.LogFile);
        Assert.NotEqual(_paths.History(Models.ToolId.Claude), fake.History(Models.ToolId.Claude));
    }

    [Fact]
    public void Daily_chart_defaults_to_trend_over_7_days()
    {
        var settings = new AppSettings();

        Assert.Equal(Charts.DailyChartMode.Trend, settings.DailyChartMode);
        Assert.Equal(7, settings.DailyChartDays);
    }

    [Fact]
    public void Daily_chart_choice_survives_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { DailyChartMode = Charts.DailyChartMode.Grid, DailyChartDays = 90 };

        store.Save(settings);

        Assert.Equal(settings, store.Load());
    }

    [Fact]
    public void Settings_from_before_q6_keep_their_values()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Settings, """{ "PopoverPinned": true }""");

        var settings = new SettingsStore(_paths).Load();

        Assert.True(settings.PopoverPinned);
        Assert.Equal(7, settings.DailyChartDays);
    }

    private AppSettings LoadFrom(string json)
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Settings, json);
        return new SettingsStore(_paths).Load();
    }

    [Fact]
    public void Q7_defaults_follow_the_design()
    {
        var settings = new AppSettings();

        Assert.Equal(LanguageChoice.System, settings.Language);
        Assert.False(settings.HotkeyEnabled);
        Assert.Equal(DayOfWeek.Monday, settings.WeekStart);
        Assert.True(settings.NotificationsEnabled);
        Assert.Equal(ThresholdMode.SeventyNinety, settings.ThresholdMode);
        Assert.True(settings.ResetNotice);
        Assert.False(settings.UnderUseNotice);
    }

    [Fact]
    public void Q7_settings_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings
        {
            Language = LanguageChoice.English,
            HotkeyEnabled = true,
            WeekStart = DayOfWeek.Sunday,
            NotificationsEnabled = false,
            ThresholdMode = ThresholdMode.EveryTen,
            ResetNotice = false,
            UnderUseNotice = true,
        };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Fact]
    public void Q8_defaults_dock_the_readout_with_pace()
    {
        var settings = new AppSettings();

        Assert.True(settings.ReadoutEnabled);
        Assert.True(settings.ReadoutDocked);
        Assert.True(settings.ReadoutFiveHour);
        Assert.False(settings.ReadoutWeek);
        Assert.True(settings.ReadoutPace);
        Assert.False(settings.ReadoutTimeLeft);
        Assert.False(settings.ReadoutMonochrome);
        Assert.Equal(ReadoutTextSize.Normal, settings.ReadoutTextSize);
        Assert.False(settings.ReadoutShowRemaining);
        Assert.Null(settings.ReadoutLeft);
        Assert.Null(settings.ReadoutTop);
    }

    [Fact]
    public void Q8_settings_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings
        {
            ReadoutEnabled = false,
            ReadoutDocked = false,
            ReadoutFiveHour = false,
            ReadoutWeek = true,
            ReadoutPace = false,
            ReadoutTimeLeft = true,
            ReadoutMonochrome = true,
            ReadoutTextSize = ReadoutTextSize.Large,
            ReadoutShowRemaining = true,
            ReadoutLeft = 400,
            ReadoutTop = 300.5,
        };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Fact]
    public void Settings_from_before_q8_get_the_docked_readout()
    {
        var settings = LoadFrom("""{ "PopoverPinned": true, "HotkeyEnabled": true }""");

        Assert.True(settings.ReadoutEnabled);
        Assert.True(settings.ReadoutDocked);
        Assert.True(settings.HotkeyEnabled);
    }

    [Fact]
    public void Broken_readout_fields_fall_back_alone()
    {
        var settings = LoadFrom(
            """{ "ReadoutWeek": "Sideways", "ReadoutTextSize": 9, "ReadoutDocked": "yes", "ReadoutLeft": "far", "ReadoutTimeLeft": true }""");

        Assert.False(settings.ReadoutWeek);
        Assert.Equal(ReadoutTextSize.Normal, settings.ReadoutTextSize);
        Assert.True(settings.ReadoutDocked);
        Assert.Null(settings.ReadoutLeft);
        Assert.True(settings.ReadoutTimeLeft);
    }

    [Fact]
    public void Readout_options_come_from_the_settings()
    {
        var options = ReadoutOptions.From(new AppSettings
        {
            ReadoutFiveHour = false,
            ReadoutWeek = true,
            ReadoutPace = false,
            ReadoutTimeLeft = true,
            ReadoutShowRemaining = true,
        });

        Assert.Equal(new ReadoutOptions(false, true, false, true, true), options);
    }

    // Settings files from before Q11b still carry the old readout fields. They are ignored, the rest is kept.
    [Fact]
    public void Old_readout_fields_are_ignored_and_current_fields_kept()
    {
        var settings = LoadFrom(
            """{ "ReadoutMode": "Week", "ReadoutCompact": true, "ReadoutUltraCompact": true, "ReadoutMonochrome": true, "PopoverPinned": true, "ReadoutWeek": true }""");

        Assert.Equal(new AppSettings { ReadoutMonochrome = true, PopoverPinned = true, ReadoutWeek = true }, settings);
    }

    [Fact]
    public void Work_days_default_to_every_day() =>
        Assert.Equal(WorkDays.All, new AppSettings().WorkDays);

    [Fact]
    public void Autostart_is_off_and_tray_numbers_are_on_by_default()
    {
        var settings = new AppSettings();

        Assert.False(settings.StartWithWindows);
        Assert.True(settings.TrayNumbers);
    }

    [Fact]
    public void Older_files_without_the_new_fields_keep_the_defaults()
    {
        var settings = LoadFrom("""{ "PopoverPinned": true }""");

        Assert.False(settings.StartWithWindows);
        Assert.True(settings.TrayNumbers);
    }

    [Fact]
    public void Broken_autostart_and_tray_fields_fall_back_alone()
    {
        var settings = LoadFrom("""{ "StartWithWindows": "yes", "TrayNumbers": null, "PopoverPinned": true }""");

        Assert.False(settings.StartWithWindows);
        Assert.True(settings.TrayNumbers);
        Assert.True(settings.PopoverPinned);
    }

    [Fact]
    public void Autostart_and_tray_fields_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { StartWithWindows = true, TrayNumbers = false };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Fact]
    public void Work_days_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { WorkDays = WorkDays.Monday | WorkDays.Tuesday | WorkDays.Wednesday | WorkDays.Thursday };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Theory]
    [InlineData("\"Funday\"")]
    [InlineData("512")]
    [InlineData("\"many\"")]
    public void Broken_work_days_fall_back_to_every_day(string value) =>
        Assert.Equal(WorkDays.All, LoadFrom($$"""{ "WorkDays": {{value}}, "PopoverPinned": true }""").WorkDays);

    [Fact]
    public void No_work_days_count_as_every_day()
    {
        var week = LoadFrom("""{ "WorkDays": 0 }""").WorkWeek(TimeZoneInfo.Utc);

        Assert.True(week.CountsEveryDay);
    }

    [Fact]
    public void A_field_of_the_wrong_type_falls_back_alone()
    {
        var settings = LoadFrom("""{ "PopoverPinned": true, "DailyChartDays": "many", "WeekStart": "Sunday" }""");

        Assert.True(settings.PopoverPinned);
        Assert.Equal(7, settings.DailyChartDays);
        Assert.Equal(DayOfWeek.Sunday, settings.WeekStart);
        Assert.False(File.Exists(_paths.Settings + ".corrupt"));
    }

    [Fact]
    public void An_unknown_enum_value_falls_back_alone()
    {
        var settings = LoadFrom("""{ "DailyChartMode": "Pie", "ThresholdMode": "Sometimes", "PopoverLeft": 12.5 }""");

        Assert.Equal(Charts.DailyChartMode.Trend, settings.DailyChartMode);
        Assert.Equal(ThresholdMode.SeventyNinety, settings.ThresholdMode);
        Assert.Equal(12.5, settings.PopoverLeft);
    }

    [Fact]
    public void An_enum_number_outside_the_known_values_falls_back_alone()
    {
        var settings = LoadFrom("""{ "WeekStart": 99, "Language": 7, "ThresholdMode": 5, "PopoverPinned": true }""");

        Assert.Equal(DayOfWeek.Monday, settings.WeekStart);
        Assert.Equal(LanguageChoice.System, settings.Language);
        Assert.Equal(ThresholdMode.SeventyNinety, settings.ThresholdMode);
        Assert.True(settings.PopoverPinned);
    }

    [Fact]
    public void Null_in_a_field_that_needs_a_value_falls_back_alone()
    {
        var settings = LoadFrom("""{ "ResetNotice": null, "Language": null, "HotkeyEnabled": true }""");

        Assert.True(settings.ResetNotice);
        Assert.Equal(LanguageChoice.System, settings.Language);
        Assert.True(settings.HotkeyEnabled);
    }

    [Fact]
    public void Null_stays_allowed_where_the_field_is_optional() =>
        Assert.Null(LoadFrom("""{ "PopoverLeft": null, "PopoverPinned": true }""").PopoverLeft);

    [Fact]
    public void Unknown_fields_are_ignored() =>
        Assert.True(LoadFrom("""{ "Proxy": "http://x", "PopoverPinned": true }""").PopoverPinned);

    [Theory]
    [InlineData("[1, 2]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    public void A_file_that_is_not_an_object_gives_the_defaults_and_keeps_a_copy(string json)
    {
        Assert.Equal(new AppSettings(), LoadFrom(json));
        Assert.True(File.Exists(_paths.Settings + ".corrupt"));
    }

    [Fact]
    public void Saving_updates_the_current_settings_and_tells_listeners()
    {
        var store = new SettingsStore(_paths);
        AppSettings? seen = null;
        store.Changed += settings => seen = settings;

        store.Save(store.Current with { WeekStart = DayOfWeek.Saturday });

        Assert.Equal(DayOfWeek.Saturday, store.Current.WeekStart);
        Assert.Equal(DayOfWeek.Saturday, seen?.WeekStart);
    }

    [Fact]
    public void Current_starts_from_the_file()
    {
        LoadFrom("""{ "HotkeyEnabled": true }""");

        Assert.True(new SettingsStore(_paths).Current.HotkeyEnabled);
    }

    [Fact]
    public void Settings_without_provider_switches_keep_all_tools_on()
    {
        var settings = LoadFrom("""{ "PopoverPinned": true, "ReadoutMode": "Week" }""");

        Assert.Empty(settings.DisabledTools());
        Assert.All(Enum.GetValues<ToolId>(), tool => Assert.True(settings.IsEnabled(tool)));
    }

    [Fact]
    public void Broken_provider_switch_falls_back_to_on()
    {
        var settings = LoadFrom("""{ "CopilotEnabled": "maybe", "CodexEnabled": false }""");

        Assert.True(settings.CopilotEnabled);
        Assert.Equal([ToolId.Codex], settings.DisabledTools());
    }

    [Fact]
    public void Provider_switches_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings().WithEnabled(ToolId.Claude, false).WithEnabled(ToolId.Copilot, false);

        store.Save(settings);

        Assert.Equal(settings, store.Load());
        Assert.Equal([ToolId.Claude, ToolId.Copilot], store.Load().DisabledTools().Order());
    }

    [Fact]
    public void Enabling_again_clears_the_switch() =>
        Assert.Empty(new AppSettings().WithEnabled(ToolId.Codex, false).WithEnabled(ToolId.Codex, true).DisabledTools());

    [Fact]
    public void All_tools_off_counts_as_all_on()
    {
        var settings = Enum.GetValues<ToolId>().Aggregate(new AppSettings(), (current, tool) => current.WithEnabled(tool, false));

        Assert.Empty(settings.DisabledTools());
        Assert.True(settings.IsEnabled(ToolId.Claude));
    }

    [Theory]
    [InlineData("German", LanguageChoice.German)]
    [InlineData("English", LanguageChoice.English)]
    [InlineData("System", LanguageChoice.System)]
    public void A_stored_language_stays(string value, LanguageChoice expected) =>
        Assert.Equal(expected, LoadFrom($$"""{ "Language": "{{value}}" }""").Language);

    [Fact]
    public void Language_follows_windows_without_a_stored_value() =>
        Assert.Equal(LanguageChoice.System, LoadFrom("""{ "PopoverPinned": true }""").Language);

    [Theory]
    [InlineData("de-AT", Language.German)]
    [InlineData("de-DE", Language.German)]
    [InlineData("de", Language.German)]
    [InlineData("en-US", Language.English)]
    [InlineData("fr-FR", Language.English)]
    [InlineData("", Language.English)]
    public void System_language_follows_the_culture(string culture, Language expected) =>
        Assert.Equal(expected, LanguageChoice.System.Resolve(new CultureInfo(culture)));

    [Theory]
    [InlineData(LanguageChoice.German, Language.German)]
    [InlineData(LanguageChoice.English, Language.English)]
    public void A_chosen_language_ignores_the_culture(LanguageChoice choice, Language expected)
    {
        Assert.Equal(expected, choice.Resolve(new CultureInfo("de-AT")));
        Assert.Equal(expected, choice.Resolve(new CultureInfo("en-US")));
    }

    [Fact]
    public void Color_scheme_defaults_to_windows_11() =>
        Assert.Equal(ColorScheme.Windows11, LoadFrom("""{ "PopoverPinned": true }""").ColorScheme);

    [Fact]
    public void Color_scheme_survives_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { ColorScheme = ColorScheme.Gruvbox };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Theory]
    [InlineData("\"Solarized\"")]
    [InlineData("7")]
    [InlineData("null")]
    public void Broken_color_scheme_falls_back_alone(string value)
    {
        var settings = LoadFrom($$"""{ "ColorScheme": {{value}}, "PopoverPinned": true }""");

        Assert.Equal(ColorScheme.Windows11, settings.ColorScheme);
        Assert.True(settings.PopoverPinned);
    }

    [Fact]
    public void Icon_colors_default_to_monochrome() =>
        Assert.Equal(IconColors.Monochrome, LoadFrom("""{ "PopoverPinned": true }""").IconColors);

    [Fact]
    public void Icon_colors_survive_a_round_trip()
    {
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { IconColors = IconColors.Original };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Theory]
    [InlineData("\"Rainbow\"")]
    [InlineData("5")]
    public void Broken_icon_colors_fall_back_alone(string value)
    {
        var settings = LoadFrom($$"""{ "IconColors": {{value}}, "PopoverPinned": true }""");

        Assert.Equal(IconColors.Monochrome, settings.IconColors);
        Assert.True(settings.PopoverPinned);
    }

    [Fact]
    public void Icons_live_in_their_own_folder()
    {
        Assert.Equal(Path.Combine(_paths.Root, "icons"), _paths.Icons);
        Assert.Equal(Path.Combine(_paths.Root, "icons", "copilot.svg"), _paths.Icon(ToolId.Copilot, "svg"));
    }

    [Fact]
    public void Readout_side_defaults_to_right_and_survives_a_round_trip()
    {
        Assert.Equal(ReadoutSide.Right, new AppSettings().ReadoutSide);
        var store = new SettingsStore(_paths);
        var settings = new AppSettings { ReadoutSide = ReadoutSide.Left };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(_paths).Load());
    }

    [Fact]
    public void Broken_readout_side_falls_back_alone()
    {
        var settings = LoadFrom("""{ "ReadoutSide": "Middle", "ReadoutDocked": false }""");

        Assert.Equal(ReadoutSide.Right, settings.ReadoutSide);
        Assert.False(settings.ReadoutDocked);
    }
}

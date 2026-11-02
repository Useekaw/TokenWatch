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
}

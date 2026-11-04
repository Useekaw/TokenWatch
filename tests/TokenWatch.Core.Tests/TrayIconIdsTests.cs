using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class TrayIconIdsTests
{
    private const string Exe = @"C:\Tools\TokenWatch\TokenWatch.App.exe";

    [Fact]
    public void Same_path_gives_the_same_ids()
    {
        Assert.Equal(TrayIconIds.App(Exe), TrayIconIds.App(Exe));
        Assert.Equal(TrayIconIds.For(Exe, ToolId.Codex), TrayIconIds.For(Exe, ToolId.Codex));
    }

    [Fact]
    public void Case_of_the_path_does_not_matter() =>
        Assert.Equal(TrayIconIds.App(Exe), TrayIconIds.App(Exe.ToLowerInvariant()));

    [Fact]
    public void Another_path_gives_other_ids()
    {
        const string moved = @"D:\Apps\TokenWatch\TokenWatch.App.exe";

        Assert.NotEqual(TrayIconIds.App(Exe), TrayIconIds.App(moved));
        Assert.NotEqual(TrayIconIds.For(Exe, ToolId.Claude), TrayIconIds.For(moved, ToolId.Claude));
    }

    [Fact]
    public void Every_icon_has_its_own_id()
    {
        var ids = Enum.GetValues<ToolId>().Select(tool => TrayIconIds.For(Exe, tool)).Append(TrayIconIds.App(Exe)).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }
}

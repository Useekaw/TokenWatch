using TokenWatch.Core.Startup;

namespace TokenWatch.Core.Tests;

public class AutostartTests
{
    private const string Exe = @"C:\Tools\TokenWatch\TokenWatch.App.exe";

    [Fact]
    public void Command_quotes_the_path() =>
        Assert.Equal("\"C:\\Tools\\Token Watch\\TokenWatch.App.exe\"", Autostart.Command(@"C:\Tools\Token Watch\TokenWatch.App.exe"));

    [Fact]
    public void On_without_a_value_writes_one() =>
        Assert.Equal(AutostartChange.Write, Autostart.Decide(true, null, Exe));

    [Fact]
    public void On_with_the_same_path_changes_nothing() =>
        Assert.Equal(AutostartChange.None, Autostart.Decide(true, Autostart.Command(Exe), Exe));

    [Fact]
    public void On_ignores_case_and_surrounding_spaces() =>
        Assert.Equal(AutostartChange.None, Autostart.Decide(true, " \"c:\\tools\\tokenwatch\\TOKENWATCH.APP.EXE\" ", Exe));

    [Fact]
    public void On_after_a_move_writes_the_new_path() =>
        Assert.Equal(AutostartChange.Write, Autostart.Decide(true, "\"D:\\Old\\TokenWatch\\TokenWatch.App.exe\"", Exe));

    [Fact]
    public void On_with_an_unquoted_path_writes_the_quoted_one() =>
        Assert.Equal(AutostartChange.Write, Autostart.Decide(true, Exe, Exe));

    [Fact]
    public void On_with_an_empty_value_writes_one() =>
        Assert.Equal(AutostartChange.Write, Autostart.Decide(true, "", Exe));

    [Fact]
    public void Off_with_a_value_removes_it() =>
        Assert.Equal(AutostartChange.Remove, Autostart.Decide(false, Autostart.Command(Exe), Exe));

    [Fact]
    public void Off_with_a_value_of_another_path_removes_it() =>
        Assert.Equal(AutostartChange.Remove, Autostart.Decide(false, "\"D:\\Old\\TokenWatch.App.exe\"", Exe));

    [Fact]
    public void Off_without_a_value_changes_nothing() =>
        Assert.Equal(AutostartChange.None, Autostart.Decide(false, null, Exe));

    [Theory]
    [InlineData(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x03, 0, 0, 0, 0x8A, 0x1F, 0x2B, 0x44, 0x10, 0x4F, 0xDB, 0x01 }, true)]
    [InlineData(new byte[] { 0x07 }, true)]
    [InlineData(new byte[0], false)]
    public void Task_manager_switch_is_read_from_the_first_byte(byte[] approved, bool blocked) =>
        Assert.Equal(blocked, Autostart.IsBlocked(approved));

    [Fact]
    public void Missing_task_manager_entry_is_not_blocked() =>
        Assert.False(Autostart.IsBlocked(null));
}

using System.Text;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Tests;

public sealed class IncrementalJsonlReaderTests : IDisposable
{
    private readonly string _path = Path.Combine(Directory.CreateTempSubdirectory("tokenwatch-").FullName, "log.jsonl");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);

    private (List<string> Lines, long Offset, bool Restarted) Read(long offset)
    {
        var lines = new List<string>();
        var restarted = false;
        var end = IncrementalJsonlReader.Read(
            _path,
            offset,
            (line, _) => lines.Add(Encoding.UTF8.GetString(line.Span)),
            () => restarted = true);
        return (lines, end, restarted);
    }

    [Fact]
    public void Reads_complete_lines_and_returns_the_end()
    {
        File.WriteAllText(_path, "one\ntwo\n");

        var result = Read(0);

        Assert.Equal(["one", "two"], result.Lines);
        Assert.Equal(8, result.Offset);
        Assert.False(result.Restarted);
    }

    [Fact]
    public void Open_last_line_waits_until_it_is_complete()
    {
        File.WriteAllText(_path, "one\ntw");

        var first = Read(0);
        Assert.Equal(["one"], first.Lines);
        Assert.Equal(4, first.Offset);

        File.AppendAllText(_path, "o\n");

        var second = Read(first.Offset);
        Assert.Equal(["two"], second.Lines);
        Assert.Equal(8, second.Offset);
    }

    [Fact]
    public void Continues_at_the_offset()
    {
        File.WriteAllText(_path, "one\ntwo\n");

        Assert.Equal(["two"], Read(4).Lines);
    }

    [Fact]
    public void Offset_at_the_end_reads_nothing()
    {
        File.WriteAllText(_path, "one\n");

        var result = Read(4);

        Assert.Empty(result.Lines);
        Assert.Equal(4, result.Offset);
        Assert.False(result.Restarted);
    }

    [Fact]
    public void Shorter_file_starts_over()
    {
        File.WriteAllText(_path, "new\n");

        var result = Read(100);

        Assert.Equal(["new"], result.Lines);
        Assert.Equal(4, result.Offset);
        Assert.True(result.Restarted);
    }

    [Fact]
    public void Line_callback_gets_the_offset_behind_each_line()
    {
        File.WriteAllText(_path, "one\ntwo\n");
        var offsets = new List<long>();

        IncrementalJsonlReader.Read(_path, 0, (_, end) => offsets.Add(end));

        Assert.Equal([4, 8], offsets);
    }

    [Fact]
    public void Carriage_returns_and_empty_lines_are_dropped()
    {
        File.WriteAllText(_path, "one\r\n\r\n\ntwo\r\n");

        Assert.Equal(["one", "two"], Read(0).Lines);
    }

    [Fact]
    public void Multi_byte_text_and_long_lines_stay_whole()
    {
        var longLine = new string('ä', 200_000);
        File.WriteAllText(_path, $"{longLine}\nö\n", new UTF8Encoding(false));

        Assert.Equal([longLine, "ö"], Read(0).Lines);
    }

    [Fact]
    public void Works_while_another_writer_holds_the_file()
    {
        using var writer = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer.Write("one\n"u8);
        writer.Flush();

        Assert.Equal(["one"], Read(0).Lines);
    }
}

using System.Text;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tokenwatch-").FullName;

    private string Target => Path.Combine(_directory, "data.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static void WriteText(Stream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Writes_new_file_without_leftovers()
    {
        AtomicFile.Write(Target, stream => WriteText(stream, "neu"));

        Assert.Equal("neu", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".tmp"));
    }

    [Fact]
    public void Creates_missing_directory()
    {
        var nested = Path.Combine(_directory, "a", "b", "data.json");

        AtomicFile.Write(nested, stream => WriteText(stream, "neu"));

        Assert.True(File.Exists(nested));
    }

    [Fact]
    public void Replaces_existing_file()
    {
        File.WriteAllText(Target, "alt");

        AtomicFile.Write(Target, stream => WriteText(stream, "neu"));

        Assert.Equal("neu", File.ReadAllText(Target));
    }

    [Fact]
    public void Aborted_write_keeps_the_old_file()
    {
        File.WriteAllText(Target, "alt");

        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(Target, stream =>
        {
            WriteText(stream, "halb");
            throw new InvalidOperationException();
        }));

        Assert.Equal("alt", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".tmp"));
    }

    [Fact]
    public void Failed_move_keeps_the_old_file()
    {
        File.WriteAllText(Target, "alt");

        Assert.Throws<IOException>(() => AtomicFile.Write(
            Target,
            stream => WriteText(stream, "neu"),
            (_, _) => throw new IOException()));

        Assert.Equal("alt", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".tmp"));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void Move_is_retried_on_a_short_lock(Type failure)
    {
        var attempts = 0;

        AtomicFile.Write(Target, stream => WriteText(stream, "neu"), (source, target) =>
        {
            if (++attempts == 1)
            {
                throw (Exception)Activator.CreateInstance(failure)!;
            }

            File.Move(source, target, overwrite: true);
        });

        Assert.Equal(2, attempts);
        Assert.Equal("neu", File.ReadAllText(Target));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void WithRetry_returns_the_value_after_two_failures(Type failure)
    {
        var calls = 0;

        var result = AtomicFile.WithRetry(() =>
        {
            if (++calls <= 2)
            {
                throw (Exception)Activator.CreateInstance(failure)!;
            }

            return "ok";
        });

        Assert.Equal("ok", result);
        Assert.Equal(3, calls);
    }

    [Fact]
    public void WithRetry_gives_up_after_four_attempts()
    {
        var calls = 0;

        Assert.Throws<IOException>(() => AtomicFile.WithRetry<int>(() =>
        {
            calls++;
            throw new IOException();
        }));

        Assert.Equal(4, calls);
    }

    [Fact]
    public void WithRetry_does_not_retry_other_exceptions()
    {
        var calls = 0;

        Assert.Throws<InvalidOperationException>(() => AtomicFile.WithRetry<int>(() =>
        {
            calls++;
            throw new InvalidOperationException();
        }));

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Temp_file_that_cannot_be_deleted_does_not_fail_the_write()
    {
        File.WriteAllText(Target, "alt");

        AtomicFile.Write(
            Target,
            stream => WriteText(stream, "neu"),
            (source, target) =>
            {
                // A non-empty directory under the temp name makes File.Delete throw.
                File.Move(source, target, overwrite: true);
                Directory.CreateDirectory(Path.Combine(source, "belegt"));
            });

        Assert.Equal("neu", File.ReadAllText(Target));
    }

    [Fact]
    public void Parallel_writes_to_one_file_stay_whole()
    {
        var payloads = Enumerable.Range(0, 8).Select(i => new string((char)('a' + i), 4096)).ToArray();

        Parallel.ForEach(payloads, payload => AtomicFile.Write(Target, stream => WriteText(stream, payload)));

        Assert.Contains(File.ReadAllText(Target), payloads);
        Assert.False(File.Exists(Target + ".tmp"));
    }
}

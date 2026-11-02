namespace TokenWatch.Core.Parsing;

public static class IncrementalJsonlReader
{
    private const int BufferSize = 64 * 1024;
    private const byte LineFeed = (byte)'\n';
    private const byte CarriageReturn = (byte)'\r';

    // onLine gets each complete line and the offset behind it, so a caller can stop at any line without loss.
    public static long Read(string path, long offset, Action<ReadOnlyMemory<byte>, long> onLine, Action? onRestart = null)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            BufferSize,
            FileOptions.SequentialScan);

        if (stream.Length < offset)
        {
            offset = 0;
            onRestart?.Invoke();
        }

        stream.Seek(offset, SeekOrigin.Begin);

        var buffer = new byte[BufferSize];
        using var line = new MemoryStream();
        var position = offset;

        for (var read = stream.Read(buffer); read > 0; read = stream.Read(buffer))
        {
            var chunk = buffer.AsSpan(0, read);

            for (var feed = chunk.IndexOf(LineFeed); feed >= 0; feed = chunk.IndexOf(LineFeed))
            {
                line.Write(chunk[..feed]);
                position += line.Length + 1;
                Emit(line, position, onLine);
                line.SetLength(0);
                chunk = chunk[(feed + 1)..];
            }

            line.Write(chunk);
        }

        return position;
    }

    private static void Emit(MemoryStream line, long position, Action<ReadOnlyMemory<byte>, long> onLine)
    {
        var bytes = line.GetBuffer().AsMemory(0, (int)line.Length);
        if (!bytes.IsEmpty && bytes.Span[^1] == CarriageReturn)
        {
            bytes = bytes[..^1];
        }

        if (!bytes.IsEmpty)
        {
            onLine(bytes, position);
        }
    }
}

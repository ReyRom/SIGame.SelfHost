using System.IO.Compression;

namespace SelfHost;

// Results.File needs Length and Seek for HTTP ranges. Deflated entries cannot
// seek, so discard the prefix on first read using the caller's bounded buffer.
internal sealed class MediaStream(ZipArchiveEntry entry) : Stream
{
    private Stream input = entry.Open();
    private long offset;
    private long position;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => entry.Length;
    public override long Position
    {
        get => position;
        set => position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public override long Seek(long value, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => value,
        SeekOrigin.Current => checked(position + value),
        SeekOrigin.End => checked(Length + value),
        _ => throw new ArgumentOutOfRangeException(nameof(origin))
    };

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty || position >= Length) return 0;
        if (position != offset && input.CanSeek)
            offset = input.Seek(position, SeekOrigin.Begin);
        if (position < offset)
        {
            input.Dispose();
            input = entry.Open();
            offset = 0;
        }
        while (offset < position)
        {
            var skip = (int)Math.Min(buffer.Length, position - offset);
            await input.ReadExactlyAsync(buffer[..skip], cancellationToken);
            offset += skip;
        }
        var count = await input.ReadAsync(buffer[..(int)Math.Min(buffer.Length, Length - position)], cancellationToken);
        position = offset += count;
        return count;
    }

    public override int Read(byte[] buffer, int start, int count) =>
        ReadAsync(buffer.AsMemory(start, count)).AsTask().GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        if (disposing) input.Dispose();
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

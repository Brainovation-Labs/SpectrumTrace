using System.IO.Compression;

namespace SpectrumTrace.Importers;

internal static class SourceFile {
    /// <summary>Opens a file, unpacking it when its contents (not its name) say it is compressed.</summary>
    public static Stream Open(string path) => Unpacked(File.OpenRead(path));

    /// <param name="content">Must be able to seek. Belongs to the result.</param>
    public static Stream Unpacked(Stream content) {
        bool compressed = content.ReadByte() == 0x1F && content.ReadByte() == 0x8B;
        content.Position = 0;
        return compressed ? new GZipStream(content, CompressionMode.Decompress) : content;
    }
}

/// <summary>Puts back what had to be read from a stream that can't seek.</summary>
internal class JoinedStream(ReadOnlyMemory<byte> start, Stream rest) : Stream {
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) {
        if (_position == start.Length) {
            return rest.Read(buffer);
        }

        int length = Math.Min(buffer.Length, start.Length - _position);
        start.Span.Slice(_position, length).CopyTo(buffer);
        _position += length;
        return length;
    }

    public override void Flush() {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing) {
        if (disposing) {
            rest.Dispose();
        }

        base.Dispose(disposing);
    }
}

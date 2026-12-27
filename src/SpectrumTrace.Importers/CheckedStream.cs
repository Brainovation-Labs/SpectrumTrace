namespace SpectrumTrace.Importers;

/// <summary>
/// Compares what is read with the size and checksum that were promised. .NET's zip reader leaves the checksum to its
/// caller, so without this a damaged file would be taken for a good one.
/// </summary>
internal sealed class CheckedStream(Stream inner, long expectedLength, uint expectedCrc) : Stream {
    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i => {
        uint value = (uint)i;
        for (int bit = 0; bit < 8; bit++) {
            value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320;
        }

        return value;
    })];

    private uint _crc = uint.MaxValue;
    private long _length;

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
        if (buffer.IsEmpty) {
            return 0;
        }

        int read = inner.Read(buffer);
        _length += read;
        uint crc = _crc;
        foreach (byte value in buffer[..read]) {
            crc = Table[(byte)(crc ^ value)] ^ (crc >> 8);
        }

        _crc = crc;
        if (_length > expectedLength || (read == 0 && (_length != expectedLength || ~_crc != expectedCrc))) {
            throw new InvalidDataException("The file isn't what the archive says it should be.");
        }

        return read;
    }

    public override void Flush() {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing) {
        if (disposing) {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}

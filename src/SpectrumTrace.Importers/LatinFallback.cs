using System.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads bytes that aren't valid UTF-8 as Latin-1. The WiGLE app writes its KML files in Latin-1, although they say
/// that they are UTF-8. Without this, an "é" in a network name would be lost.
/// </summary>
internal sealed class LatinFallback : DecoderFallback {
    /// <summary>The first byte that stands for a printable character. Those below it are controls.</summary>
    private const byte FirstPrintable = 0xA0;

    /// <summary>How many characters were read this way.</summary>
    public long Count { get; private set; }

    public override int MaxCharCount => 1;

    public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer(this);

    private sealed class Buffer(LatinFallback owner) : DecoderFallbackBuffer {
        private byte[] _bytes = [];
        private int _position;

        public override int Remaining => _bytes.Length - _position;

        public override bool Fallback(byte[] bytesUnknown, int index) {
            _bytes = bytesUnknown;
            _position = 0;
            return bytesUnknown.Length > 0;
        }

        public override char GetNextChar() {
            if (Remaining == 0) {
                return '\0'; // Means "no more".
            }

            byte value = _bytes[_position++];
            if (value < FirstPrintable) {
                return '\uFFFD';
            }

            owner.Count++;
            return (char)value;
        }

        public override bool MovePrevious() {
            if (_position == 0) {
                return false;
            }

            _position--;
            return true;
        }

        public override void Reset() => (_bytes, _position) = ([], 0);
    }
}

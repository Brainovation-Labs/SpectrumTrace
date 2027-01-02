using System.Globalization;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// A hardware address as Kismet writes it. Most have six bytes, but those of some IEEE 802.15.4 devices have eight. For
/// radios without such addresses, among them aircraft and sensors, Kismet makes them up.
/// </summary>
public readonly record struct KismetAddress {
    private KismetAddress(ulong value, int length) => (Value, Length) = (value, length);

    /// <summary>The bytes as one number, the first byte being the highest.</summary>
    public ulong Value { get; }

    /// <summary>How many bytes it has, 6 or 8.</summary>
    public int Length { get; }

    /// <summary>The address as the rest of the library knows it, or null if it has eight bytes.</summary>
    public MacAddress? Mac => Length == 6 && MacAddress.TryParse(ToString(), out MacAddress mac) ? mac : null;

    public static KismetAddress From(MacAddress mac) => TryParse(mac.ToString(), out KismetAddress address) ? address : default;

    /// <summary>Reads six or eight bytes with colons between them, in upper or lower case.</summary>
    public static bool TryParse(string? text, out KismetAddress result) {
        result = default;
        if (text is not { Length: 17 or 23 }) {
            return false;
        }

        ulong value = 0;
        for (int i = 0; i < text.Length; i += 3) {
            bool isSeparated = i + 2 == text.Length || text[i + 2] == ':';
            if (!isSeparated || !byte.TryParse(text.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte part)) {
                return false;
            }

            value = (value << 8) | part;
        }

        result = new KismetAddress(value, (text.Length + 1) / 3);
        return true;
    }

    public override string ToString() {
        ulong value = Value;
        int length = Length;
        return string.Join(':', Enumerable.Range(1, length)
            .Select(i => ((byte)(value >> (8 * (length - i)))).ToString("x2", CultureInfo.InvariantCulture)));
    }
}

/// <summary>What Kismet tells devices apart by. Different radios can have the same address.</summary>
/// <param name="Phy">Kismet's word for the radio, such as <c>IEEE802.11</c>, <c>Bluetooth</c> or <c>BTLE</c>.</param>
public readonly record struct KismetDeviceId(string Phy, KismetAddress Address) {
    public override string ToString() => $"{Phy}/{Address}";
}

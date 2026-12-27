using System.Globalization;

namespace SpectrumTrace.Domain.Values;

/// <summary>A 48-bit hardware address. The canonical text form is lowercase and colon-separated.</summary>
public readonly record struct MacAddress {
    private const ulong LocallyAdministeredBit = 0x02_00_00_00_00_00;
    private const ulong MulticastBit = 0x01_00_00_00_00_00;

    private readonly ulong _value;

    private MacAddress(ulong value) => _value = value;

    /// <summary>
    /// True when the address was assigned by software (randomized or hotspot addresses) rather than by the manufacturer.
    /// The OUI of such an address says nothing about the vendor.
    /// </summary>
    public bool IsLocallyAdministered => (_value & LocallyAdministeredBit) != 0;

    public bool IsMulticast => (_value & MulticastBit) != 0;

    public bool IsBroadcast => _value == 0xFF_FF_FF_FF_FF_FF;

    /// <summary>The first 24 bits as six uppercase hex digits, the form used by the IEEE registry.</summary>
    public string Oui => Prefix(6);

    /// <summary>The first <paramref name="digits"/> hex digits in uppercase. The IEEE assigns blocks of 6, 7 and 9.</summary>
    public string Prefix(int digits) {
        ArgumentOutOfRangeException.ThrowIfLessThan(digits, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(digits, 12);
        return (_value >> (48 - (4 * digits))).ToString($"X{digits}", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Accepts <c>aa:bb:cc:dd:ee:ff</c>, <c>aa-bb-cc-dd-ee-ff</c>, <c>aabb.ccdd.eeff</c> and <c>aabbccddeeff</c>, in any case.
    /// Separators must be consistent, so a truncated or damaged address is refused instead of being guessed at.
    /// </summary>
    public static bool TryParse(string? text, out MacAddress result) {
        result = default;
        ReadOnlySpan<char> span = text.AsSpan().Trim();

        (int groupLength, char separator) = span.Length switch {
            12 => (12, '\0'),
            14 => (4, '.'),
            17 => (2, span[2]),
            _ => (0, '\0'),
        };

        if (groupLength == 0 || (span.Length == 17 && separator is not (':' or '-'))) {
            return false;
        }

        ulong value = 0;
        for (int i = 0; i < span.Length; i++) {
            bool expectSeparator = (i + 1) % (groupLength + 1) == 0;
            if (expectSeparator) {
                if (span[i] != separator) {
                    return false;
                }

                continue;
            }

            if (!char.IsAsciiHexDigit(span[i])) {
                return false;
            }

            value = (value << 4) | (uint)Convert.ToInt32(span[i].ToString(), 16);
        }

        result = new MacAddress(value);
        return true;
    }

    public override string ToString() {
        string hex = _value.ToString("x12", CultureInfo.InvariantCulture);
        return string.Join(':', hex.Chunk(2).Select(pair => new string(pair)));
    }
}

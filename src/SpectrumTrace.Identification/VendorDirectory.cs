using System.Globalization;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Identification;

/// <summary>Looks up who or what is behind an address or a Bluetooth number, using the registries the user has loaded.</summary>
/// <param name="organizations">By address prefix, as 6, 7 or 9 uppercase hex digits.</param>
/// <param name="companies">By Bluetooth company identifier, in decimal.</param>
public sealed class VendorDirectory(IReadOnlyDictionary<string, string> organizations, IReadOnlyDictionary<string, string> companies) {
    /// <summary>What the Bluetooth standard adds to a short number to make it a full UUID.</summary>
    private const string BluetoothBase = "-0000-1000-8000-00805f9b34fb";

    /// <summary>
    /// The IEEE splits some 24-bit blocks between several organizations, so the longest prefix has to win.
    /// </summary>
    private static readonly int[] PrefixDigits = [9, 7, 6];

    private IReadOnlyDictionary<string, string> CompanyIds { get; init; } = new Dictionary<string, string>();

    private IReadOnlyDictionary<string, string> Services { get; init; } = new Dictionary<string, string>();

    private IReadOnlyDictionary<string, string> Appearances { get; init; } = new Dictionary<string, string>();

    /// <summary>A name applies when the bits under the mask have the value.</summary>
    private IReadOnlyList<(int Mask, int Value, string Name)> Classes { get; init; } = [];

    /// <param name="registries">Any of the lists. Where two of the same kind disagree, the later one counts.</param>
    public static VendorDirectory From(IEnumerable<Registry> registries) {
        ArgumentNullException.ThrowIfNull(registries);
        ILookup<RegistryKind, Registry> byKind = registries.ToLookup(r => r.Kind switch {
            RegistryKind.IeeeMaM or RegistryKind.IeeeMaS or RegistryKind.IeeeIab => RegistryKind.IeeeMaL,
            _ => r.Kind,
        });
        return new VendorDirectory(Merge(RegistryKind.IeeeMaL), Merge(RegistryKind.BtCompany)) {
            CompanyIds = Merge(RegistryKind.IeeeCid),
            Services = Merge(RegistryKind.BtService),
            Appearances = Merge(RegistryKind.BtAppearance),
            Classes = [.. Merge(RegistryKind.BtClass).Select(e => ReadPattern(e.Key, e.Value)).OfType<(int, int, string)>()],
        };

        Dictionary<string, string> Merge(RegistryKind kind) {
            Dictionary<string, string> names = [];
            foreach ((string number, string name) in byKind[kind].SelectMany(r => r.Entries)) {
                names[number] = name;
            }

            return names;
        }
    }

    public string? OrganizationOf(MacAddress address) => address.IsLocallyAdministered
        ? null
        : PrefixDigits.Select(digits => organizations.GetValueOrDefault(address.Prefix(digits))).FirstOrDefault(o => o is not null);

    /// <summary>
    /// Whose company ID (CID) an address begins with. Only addresses that software chose can begin with one. A random address
    /// can also do so by chance.
    /// </summary>
    public string? CompanyIdOwnerOf(MacAddress address) =>
        address.IsLocallyAdministered ? CompanyIds.GetValueOrDefault(address.Oui) : null;

    public string? CompanyOf(string companyId) => companies.GetValueOrDefault(companyId);

    /// <param name="serviceUuid">A full UUID, or a short one of four digits. Only those that have a short form are listed.</param>
    public string? ServiceOf(string serviceUuid) {
        ArgumentNullException.ThrowIfNull(serviceUuid);
        bool isLong = serviceUuid.Length == 8 + BluetoothBase.Length
            && serviceUuid.StartsWith("0000", StringComparison.Ordinal)
            && serviceUuid.EndsWith(BluetoothBase, StringComparison.OrdinalIgnoreCase);
        return Services.GetValueOrDefault((isLong ? serviceUuid[4..8] : serviceUuid).ToUpperInvariant());
    }

    /// <param name="appearance">The value a Bluetooth LE device sends, in decimal.</param>
    /// <returns>The category, such as a watch, and then the kind within it, as far as they are listed.</returns>
    public IReadOnlyList<string> AppearanceOf(string appearance) => ReadNumber(appearance) is { } value
        ? [.. new[] { value & ~0x3F, value }.Distinct()
            .Select(v => Appearances.GetValueOrDefault(v.ToString(CultureInfo.InvariantCulture))).OfType<string>()]
        : [];

    /// <param name="classOfDevice">The value a Bluetooth Classic device sends, in decimal.</param>
    /// <returns>The names of its major and minor class and of its kinds of service, as far as they are listed.</returns>
    public IReadOnlyList<string> ClassOf(string classOfDevice) => ReadNumber(classOfDevice) is { } value
        ? [.. Classes.Where(c => (value & c.Mask) == c.Value).Select(c => c.Name)]
        : [];

    private static int? ReadNumber(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;

    private static (int Mask, int Value, string Name)? ReadPattern(string key, string name) => key.Split(':') is [string mask, string value]
        && int.TryParse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int bits)
        && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int expected)
            ? (bits, expected, name)
            : null;
}

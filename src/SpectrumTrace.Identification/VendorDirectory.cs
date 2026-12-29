using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Identification;

/// <summary>Looks up who or what is behind an address, a manufacturer ID or a service number, using the registries the user has loaded.</summary>
/// <param name="organizations">By address prefix, as 6, 7 or 9 uppercase hex digits.</param>
/// <param name="companies">By Bluetooth company identifier, in decimal.</param>
/// <param name="services">By Bluetooth service number, as four uppercase hex digits.</param>
public sealed class VendorDirectory(
    IReadOnlyDictionary<string, string> organizations,
    IReadOnlyDictionary<string, string> companies,
    IReadOnlyDictionary<string, string>? services = null) {
    /// <summary>What the Bluetooth standard adds to a short number to make it a full UUID.</summary>
    private const string BluetoothBase = "-0000-1000-8000-00805f9b34fb";

    /// <summary>
    /// The IEEE splits some 24-bit blocks between several organizations, so the longest prefix has to win.
    /// </summary>
    private static readonly int[] PrefixDigits = [9, 7, 6];

    /// <param name="registries">Any of the lists. Where two of the same kind disagree, the later one counts.</param>
    public static VendorDirectory From(IEnumerable<Registry> registries) {
        ArgumentNullException.ThrowIfNull(registries);
        Dictionary<string, string> organizations = [];
        Dictionary<string, string> companies = [];
        Dictionary<string, string> services = [];
        foreach (Registry registry in registries) {
            Dictionary<string, string> names = registry.Kind switch {
                RegistryKind.BtCompany => companies,
                RegistryKind.BtService => services,
                _ => organizations,
            };
            foreach ((string number, string name) in registry.Entries) {
                names[number] = name;
            }
        }

        return new VendorDirectory(organizations, companies, services);
    }

    public string? OrganizationOf(MacAddress address) => address.IsLocallyAdministered
        ? null
        : PrefixDigits.Select(digits => organizations.GetValueOrDefault(address.Prefix(digits))).FirstOrDefault(o => o is not null);

    public string? CompanyOf(string companyId) => companies.GetValueOrDefault(companyId);

    /// <param name="serviceUuid">A full UUID, or a short one of four digits. Only those that have a short form are listed.</param>
    public string? ServiceOf(string serviceUuid) {
        ArgumentNullException.ThrowIfNull(serviceUuid);
        bool isLong = serviceUuid.Length == 8 + BluetoothBase.Length
            && serviceUuid.StartsWith("0000", StringComparison.Ordinal)
            && serviceUuid.EndsWith(BluetoothBase, StringComparison.OrdinalIgnoreCase);
        return services?.GetValueOrDefault((isLong ? serviceUuid[4..8] : serviceUuid).ToUpperInvariant());
    }
}

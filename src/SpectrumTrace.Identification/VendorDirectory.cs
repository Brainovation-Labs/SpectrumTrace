using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Identification;

/// <summary>Looks up who is behind an address or a manufacturer ID, using the registries the user has loaded.</summary>
/// <param name="organizations">By address prefix, as 6, 7 or 9 uppercase hex digits.</param>
/// <param name="companies">By Bluetooth company identifier, in decimal.</param>
public sealed class VendorDirectory(IReadOnlyDictionary<string, string> organizations, IReadOnlyDictionary<string, string> companies) {
    /// <summary>
    /// The IEEE splits some 24-bit blocks between several organizations, so the longest prefix has to win.
    /// </summary>
    private static readonly int[] PrefixDigits = [9, 7, 6];

    /// <param name="registries">Any of the lists. Where two of the same kind disagree, the later one counts.</param>
    public static VendorDirectory From(IEnumerable<Registry> registries) {
        ArgumentNullException.ThrowIfNull(registries);
        Dictionary<string, string> organizations = [];
        Dictionary<string, string> companies = [];
        foreach (Registry registry in registries) {
            Dictionary<string, string> names = registry.Kind == RegistryKind.BtCompany ? companies : organizations;
            foreach ((string number, string name) in registry.Entries) {
                names[number] = name;
            }
        }

        return new VendorDirectory(organizations, companies);
    }

    public string? OrganizationOf(MacAddress address) => address.IsLocallyAdministered
        ? null
        : PrefixDigits.Select(digits => organizations.GetValueOrDefault(address.Prefix(digits))).FirstOrDefault(o => o is not null);

    public string? CompanyOf(string companyId) => companies.GetValueOrDefault(companyId);
}

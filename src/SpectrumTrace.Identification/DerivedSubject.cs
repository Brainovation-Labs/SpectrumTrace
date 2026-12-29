namespace SpectrumTrace.Identification;

/// <summary>What rules can test besides the attributes of the catalog.</summary>
public static class DerivedSubject {
    /// <summary>The device's identifier in its canonical form.</summary>
    public const string Identifier = "identifier";

    /// <summary>The first 24 bits of a manufacturer-assigned address, as six uppercase hex digits.</summary>
    public const string Oui = "identifier.oui24";

    /// <summary>Who registered the address block with the IEEE.</summary>
    public const string Organization = "identifier.oui_org";

    /// <summary>Whether software chose the address, as randomized addresses are. Those say nothing about a manufacturer.</summary>
    public const string IsLocallyAdministered = "identifier.is_laa";

    /// <summary>
    /// Whose IEEE company ID a software-chosen address begins with. It says who defined the address, not who made the device.
    /// </summary>
    public const string CompanyIdOwner = "identifier.cid_org";

    /// <summary>The name behind the device's Bluetooth manufacturer ID.</summary>
    public const string ManufacturerName = "manufacturer_name";

    /// <summary>
    /// The names behind the device's Bluetooth service numbers: of a standard service, or of the company or organization
    /// that a number was assigned to.
    /// </summary>
    public const string ServiceName = "service_name";

    /// <summary>What a Bluetooth LE device says it looks like: the category, and the kind within it.</summary>
    public const string AppearanceName = "appearance_name";

    /// <summary>What a Bluetooth Classic device says it is: its major and minor class, and its kinds of service.</summary>
    public const string ClassName = "class_name";

    /// <summary>Whose device the capturing app took this for, whichever radio it was heard on.</summary>
    public const string ReportedMaker = "reported.maker";

    /// <summary>What the capturing app took the device for, whichever radio it was heard on.</summary>
    public const string ReportedCategory = "reported.category";

    /// <summary>The attributes behind those subjects that aren't read from the device's address.</summary>
    private static readonly Dictionary<string, string[]> Sources = new() {
        [ManufacturerName] = ["bluetooth.manufacturer_company_id"],
        [ServiceName] = ["bluetooth.ble.service_uuid"],
        [AppearanceName] = ["bluetooth.ble.appearance"],
        [ClassName] = ["bluetooth.classic.class_of_device"],
        [ReportedMaker] = ["wifi.reported_maker", "bluetooth.reported_maker"],
        [ReportedCategory] = ["wifi.reported_category", "bluetooth.reported_category"],
    };

    public static IReadOnlyList<string> All { get; } =
        [Identifier, Oui, Organization, IsLocallyAdministered, CompanyIdOwner, .. Sources.Keys];

    /// <summary>The attributes that must be known before the subject can be tested.</summary>
    public static IReadOnlyList<string> SourcesOf(string subject) => Sources.GetValueOrDefault(subject, []);
}

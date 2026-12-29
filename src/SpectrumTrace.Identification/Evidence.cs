namespace SpectrumTrace.Identification;

/// <summary>What an identification rests on.</summary>
public enum EvidenceKind {
    /// <summary>Who registered the device's address with the IEEE.</summary>
    AddressBlock,

    /// <summary>The company number in the device's Bluetooth messages.</summary>
    BluetoothCompany,

    /// <summary>A service the device offers over Bluetooth.</summary>
    BluetoothService,

    /// <summary>A name, which anybody can choose.</summary>
    Name,

    /// <summary>What the capturing app made of the device. SpectrumTrace can't check that.</summary>
    Reported,

    Other,
}

/// <summary>Reads from a rule's conditions what stands behind it, so that no rule has to say it separately.</summary>
public static class Evidence {
    /// <summary>Conditions that rule something out support nothing, so they don't count.</summary>
    public static IReadOnlyList<EvidenceKind> Of(IEnumerable<RuleCondition> conditions) =>
        [.. conditions.Where(c => !c.Negate).Select(c => KindOf(c.Subject)).Distinct().Order()];

    /// <summary>The list without which the conditions can't hold for any device, if there is one.</summary>
    public static RegistryKind? RegistryNeededBy(IEnumerable<RuleCondition> conditions) => conditions
        .Where(c => !c.Negate && c.Op != ConditionOperator.Empty)
        .Select(c => c.Subject switch {
            DerivedSubject.Organization => RegistryKind.IeeeMaL,
            DerivedSubject.ManufacturerName => RegistryKind.BtCompany,
            DerivedSubject.ServiceName => RegistryKind.BtService,
            DerivedSubject.CompanyIdOwner => RegistryKind.IeeeCid,
            DerivedSubject.AppearanceName => RegistryKind.BtAppearance,
            DerivedSubject.ClassName => RegistryKind.BtClass,
            _ => (RegistryKind?)null,
        })
        .FirstOrDefault(kind => kind is not null);

    private static EvidenceKind KindOf(string subject) => subject switch {
        DerivedSubject.Identifier or DerivedSubject.Oui or DerivedSubject.Organization or DerivedSubject.IsLocallyAdministered
            or DerivedSubject.CompanyIdOwner =>
            EvidenceKind.AddressBlock,
        DerivedSubject.ManufacturerName or "bluetooth.manufacturer_company_id" => EvidenceKind.BluetoothCompany,
        DerivedSubject.ReportedMaker or DerivedSubject.ReportedCategory => EvidenceKind.Reported,
        DerivedSubject.ServiceName or "bluetooth.ble.service_uuid" => EvidenceKind.BluetoothService,
        "wifi.ssid" or "wifi.probe_ssid" or "bluetooth.name" => EvidenceKind.Name,
        _ => EvidenceKind.Other,
    };
}

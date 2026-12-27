using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Observations;
using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>A cell tower. Used directly when the source doesn't say which technology it means.</summary>
/// <remarks>
/// Towers are identified as <c>mcc-mnc-area-cell</c>. What "area" and "cell" are called depends on the technology.
/// </remarks>
public partial class CellularRadio : RadioType {
    /// <summary>The largest values of the field sizes phones use, which they report when a number isn't known.</summary>
    private static readonly HashSet<string> UnknownNumbers =
        ["65535", "16777215", "268435455", "2147483647", "68719476735", "9223372036854775807"];

    internal CellularRadio() : this("cellular", "Cellular", "#E07A1F") {
        Description = "Used directly when the source doesn't say which technology it means.";
        SourceNames = ["CELL", "CELLULAR"];
        CountryCode = Add("mcc", "Mobile country code", Integer);
        NetworkCode = Add("mnc", "Mobile network code", Integer);
        Operator = Add("operator", "Operator", AttributeDataType.String, history: true, searchable: true);
    }

    private protected CellularRadio(string code, string displayName, string mapColor, CellularRadio general)
        : this(code, displayName, mapColor) =>
        (CountryCode, NetworkCode, Operator) = (general.CountryCode, general.NetworkCode, general.Operator);

#pragma warning disable CS8618 // Both constructors that call this one set the properties.
    private CellularRadio(string code, string displayName, string mapColor) : base(code, displayName, mapColor) {
    }
#pragma warning restore CS8618

    public AttributeDefinition CountryCode { get; }

    public AttributeDefinition NetworkCode { get; }

    public AttributeDefinition Operator { get; }

    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) {
        Match cell = CellIdentifier().Match(identifier);
        identity = cell.Success && !UnknownNumbers.Contains(cell.Groups["area"].Value) && !UnknownNumbers.Contains(cell.Groups["cell"].Value)
            ? new DeviceIdentity("cell_global_id", identifier)
            : null;
        return cell.Success;
    }

    [GeneratedRegex(@"^\d{3}-\d{2,3}-(?<area>\d+)-(?<cell>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CellIdentifier();
}

/// <summary>2G.</summary>
public sealed class GsmRadio : CellularRadio {
    internal GsmRadio(CellularRadio general) : base("cellular.gsm", "GSM", "#C2611A", general) {
        IsExperimental = true;
        SourceNames = ["GSM", "G", "CELLULAR/GSM"];
        LocationArea = Add("lac", "Location area code", Integer);
        CellId = Add("cid", "Cell ID", Integer);
        Arfcn = Add("arfcn", "ARFCN", Integer, AttributeScope.Observation);
    }

    public AttributeDefinition LocationArea { get; }

    public AttributeDefinition CellId { get; }

    public AttributeDefinition Arfcn { get; }
}

/// <summary>3G, in the form that followed GSM. Also called UMTS.</summary>
public sealed class WcdmaRadio : CellularRadio {
    internal WcdmaRadio(CellularRadio general) : base("cellular.wcdma", "WCDMA", "#D9822B", general) {
        IsExperimental = true;
        SourceNames = ["WCDMA", "UMTS", "D", "CELLULAR/WCDMA", "CELLULAR/UMTS"];
        LocationArea = Add("lac", "Location area code", Integer);
        CellId = Add("cid", "Cell ID", Integer);
        ScramblingCode = Add("psc", "Primary scrambling code", Integer);
        Uarfcn = Add("uarfcn", "UARFCN", Integer, AttributeScope.Observation);
    }

    public AttributeDefinition LocationArea { get; }

    public AttributeDefinition CellId { get; }

    public AttributeDefinition ScramblingCode { get; }

    public AttributeDefinition Uarfcn { get; }
}

/// <summary>CDMA, which numbers its networks by itself: it has no country or network codes.</summary>
public sealed class CdmaRadio : CellularRadio {
    internal CdmaRadio(CellularRadio general) : base("cellular.cdma", "CDMA", "#B7791F", general) {
        IsExperimental = true;
        SourceNames = ["CDMA", "C", "CELLULAR/CDMA"];
        SystemId = Add("sid", "System ID", Integer);
        NetworkId = Add("nid", "Network ID", Integer);
        BaseStationId = Add("bsid", "Base station ID", Integer);
    }

    public AttributeDefinition SystemId { get; }

    public AttributeDefinition NetworkId { get; }

    public AttributeDefinition BaseStationId { get; }
}

/// <summary>4G.</summary>
public sealed class LteRadio : CellularRadio {
    internal LteRadio(CellularRadio general) : base("cellular.lte", "LTE", "#E8963A", general) {
        SourceNames = ["LTE", "L", "CELLULAR/LTE"];
        TrackingArea = Add("tac", "Tracking area code", Integer);
        CellId = Add("eci", "E-UTRAN cell ID", Integer);
        PhysicalCellId = Add("pci", "Physical cell ID", Integer);
        Earfcn = Add("earfcn", "EARFCN", Integer, AttributeScope.Observation);
    }

    public AttributeDefinition TrackingArea { get; }

    public AttributeDefinition CellId { get; }

    public AttributeDefinition PhysicalCellId { get; }

    public AttributeDefinition Earfcn { get; }
}

/// <summary>5G.</summary>
public sealed class NrRadio : CellularRadio {
    internal NrRadio(CellularRadio general) : base("cellular.nr", "5G NR", "#F2B04B", general) {
        SourceNames = ["NR", "N", "CELLULAR/NR"];
        TrackingArea = Add("tac", "Tracking area code", Integer);
        CellId = Add("nci", "NR cell ID", Integer);
        PhysicalCellId = Add("pci", "Physical cell ID", Integer);
        NrArfcn = Add("nrarfcn", "NR-ARFCN", Integer, AttributeScope.Observation);
    }

    public AttributeDefinition TrackingArea { get; }

    public AttributeDefinition CellId { get; }

    public AttributeDefinition PhysicalCellId { get; }

    public AttributeDefinition NrArfcn { get; }
}

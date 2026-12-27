namespace SpectrumTrace.Domain.Catalog;

/// <summary>Holds radios with no type of their own yet, so their data is kept.</summary>
public sealed class OtherRadio : RadioType {
    internal OtherRadio() : base("other", "Other / unrecognized", "#7A869A") {
        Description = "Holds radios with no type of their own yet, so their data is kept.";
        SourceName = Add("phy_name", "Source radio name", AttributeDataType.String, searchable: true);
    }

    /// <summary>What the source calls the radio. With it, the devices can later move to a type of their own.</summary>
    public AttributeDefinition SourceName { get; }
}

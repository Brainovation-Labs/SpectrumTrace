namespace SpectrumTrace.Domain.Catalog;

public enum AttributeDataType {
    String,
    Integer,
    Real,
    Boolean,
    Instant,
    Enum,
    Mac,
    Uuid,
    HexBytes,
}

/// <summary>Whether a value describes the device itself or one sighting of it.</summary>
public enum AttributeScope {
    Device,
    Observation,
}

public enum AttributeCardinality {
    Single,
    Multi,
}

/// <summary>How device values are presented. Storage keeps every distinct value in both modes.</summary>
public enum AttributeHistoryMode {
    Latest,
    History,
}

/// <summary>How long an identifier can be trusted to mean the same physical device.</summary>
public enum IdentityStability {
    Stable,
    Unstable,
    Unknown,
}

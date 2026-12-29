namespace SpectrumTrace.Identification;

/// <summary>A file that a publisher offers.</summary>
/// <param name="Kind">What the file lists. More than one file can have the same kind.</param>
public sealed record RegistrySource(RegistryKind Kind, Uri Address) {
    /// <summary>What the file is called at its publisher and in a <see cref="RegistryFolder"/>.</summary>
    public string FileName => Path.GetFileName(Address.AbsolutePath);
}

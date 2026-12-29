using SpectrumTrace.Domain;

namespace SpectrumTrace.Identification;

public enum RegistryUpdateStatus {
    /// <summary>The list was downloaded and saved.</summary>
    Downloaded,

    /// <summary>The file in the folder was recent enough, so nothing was downloaded.</summary>
    Current,

    /// <summary>The list couldn't be downloaded. A file that was there before is unchanged.</summary>
    Failed,
}

/// <summary>What <see cref="RegistryFolder.UpdateAsync"/> did about one file.</summary>
/// <param name="Registry">The list as it is in the folder now, which can be an old one after a failure. Null if there is none.</param>
/// <param name="Error">Set after a failure.</param>
public sealed record RegistryUpdate(RegistrySource Source, RegistryUpdateStatus Status, Registry? Registry, Error? Error = null);

namespace SpectrumTrace.Importers.Kismet;

/// <summary>How to read a Kismet database.</summary>
public sealed record KismetLogOptions {
    /// <summary>
    /// Lets <see cref="KismetPacket.ReadBytes"/> give whole packets. They can contain what people sent, so this is off
    /// unless a program asks for it.
    /// </summary>
    public bool AllowPacketContents { get; init; }

    /// <summary>
    /// How many bytes of memory the index for <see cref="KismetDevice.Sightings"/> may need while it is built, which is 12
    /// for each packet and data record. An index that would need more goes to a temporary file, which SQLite removes when
    /// the log is closed.
    /// </summary>
    public long SightingIndexMemory { get; init; } = 256 * 1024 * 1024;
}

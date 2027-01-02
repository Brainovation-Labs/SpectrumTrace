using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>What Kismet knows about a cell tower. It reads these from a modem since its version of October 2026.</summary>
public sealed record KismetCellularDetails {
    /// <summary>The country's code. A text, because zeros at its beginning count.</summary>
    public string? CountryCode { get; init; }

    /// <summary>The network's code. A text, because <c>01</c> and <c>001</c> are different networks.</summary>
    public string? NetworkCode { get; init; }

    public string? Operator { get; init; }

    /// <summary>The number of the area that the cell belongs to.</summary>
    public long? AreaCode { get; init; }

    public long? CellId { get; init; }

    /// <summary>The short number that cells next to each other are told apart by. Kismet writes 0 also when it doesn't know it.</summary>
    public int? PhysicalCellId { get; init; }

    /// <summary>False if the modem heard only the cell's short number and channel, so that nobody can say which cell it is.</summary>
    public bool IsFullyIdentified { get; init; }

    /// <summary>Such as <c>LTE</c> or <c>NR</c>.</summary>
    public string? Technology { get; init; }

    /// <summary>The channel's number in the standards for mobile networks.</summary>
    public int? ChannelNumber { get; init; }

    public int? Band { get; init; }

    public int? BandwidthMhz { get; init; }

    /// <summary>Such as <c>FDD</c> or <c>TDD</c>.</summary>
    public string? Duplex { get; init; }

    /// <summary>The power of the cell's reference signal (RSRP), when it was last heard.</summary>
    public Dbm? Signal { get; init; }

    public Dbm? WeakestSignal { get; init; }

    public Dbm? StrongestSignal { get; init; }

    /// <summary>The power of everything on the channel (RSSI).</summary>
    public Dbm? TotalPower { get; init; }

    /// <summary>The quality of the reference signal (RSRQ), in decibels.</summary>
    public int? Quality { get; init; }

    /// <summary>How far the signal is above noise and interference (SINR), in decibels. Kismet writes 0 also when it doesn't know it.</summary>
    public int? SignalToNoise { get; init; }

    /// <summary>Whether the modem ever was connected to the cell.</summary>
    public bool WasServing { get; init; }

    public long? ObservationCount { get; init; }
}

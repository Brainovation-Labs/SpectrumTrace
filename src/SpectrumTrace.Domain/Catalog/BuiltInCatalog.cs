namespace SpectrumTrace.Domain.Catalog;

/// <summary>The radio types that SpectrumTrace knows without being told, one object for each.</summary>
public static class BuiltInCatalog {
    public static WifiRadio Wifi { get; } = new();

    public static BluetoothRadio Bluetooth { get; } = new();

    public static BluetoothClassicRadio BluetoothClassic { get; } = new(Bluetooth);

    public static BluetoothLeRadio BluetoothLe { get; } = new(Bluetooth);

    public static CellularRadio Cellular { get; } = new();

    public static GsmRadio Gsm { get; } = new(Cellular);

    public static WcdmaRadio Wcdma { get; } = new(Cellular);

    public static CdmaRadio Cdma { get; } = new(Cellular);

    public static LteRadio Lte { get; } = new(Cellular);

    public static NrRadio Nr { get; } = new(Cellular);

    public static AircraftRadio Aircraft { get; } = new();

    public static Ieee802154Radio Ieee802154 { get; } = new();

    public static ZigbeeRadio Zigbee { get; } = new(Ieee802154);

    public static ThreadRadio Thread { get; } = new(Ieee802154);

    public static SensorRadio Sensor { get; } = new();

    public static DroneRadio Drone { get; } = new();

    public static OtherRadio Other { get; } = new();

    /// <summary>All of them. <see cref="RadioCatalog.With"/> adds those that a user has defined.</summary>
    public static RadioCatalog Catalog { get; } = new(
    [
        Wifi, Bluetooth, BluetoothClassic, BluetoothLe, Cellular, Gsm, Wcdma, Cdma, Lte, Nr, Aircraft,
        Ieee802154, Zigbee, Thread, Sensor, Drone, new CustomRadioGroup(), Other,
    ]);
}

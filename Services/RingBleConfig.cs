namespace MonitorPapa.Api.Services;

public static class RingBleConfig
{
    public static readonly Guid ServiceUuid = Guid.Parse("000056ff-0000-1000-8000-00805f9b34fb");
    public static readonly Guid WriteCharacteristicUuid = Guid.Parse("000033f3-0000-1000-8000-00805f9b34fb");
    public static readonly Guid NotifyCharacteristicUuid = Guid.Parse("000033f4-0000-1000-8000-00805f9b34fb");
    public static readonly Guid BatteryServiceUuid = Guid.Parse("0000180f-0000-1000-8000-00805f9b34fb");
    public static readonly Guid BatteryLevelCharacteristicUuid = Guid.Parse("00002a19-0000-1000-8000-00805f9b34fb");

    public static readonly string[] DeviceNames =
    {
        "SMART_RING",
        "RING"
    };

    public static readonly string[] DeviceIdFragments =
    {
        "41:42:7e:93:aa:c5"
    };
}

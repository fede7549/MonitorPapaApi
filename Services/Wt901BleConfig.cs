namespace MonitorPapa.Api.Services;

public static class Wt901BleConfig
{
    public static readonly HashSet<ulong> Wt901Macs = new()
    {
        0xFEEB6C89C731
    };

    public static readonly Guid ServiceUuid =
        Guid.Parse("0000ffe5-0000-1000-8000-00805f9a34fb");

    public static readonly Guid NotifyCharacteristicUuid =
        Guid.Parse("0000ffe4-0000-1000-8000-00805f9a34fb");

    public static readonly Guid WriteCharacteristicUuid =
        Guid.Parse("0000ffe9-0000-1000-8000-00805f9a34fb");

    public static readonly string[] DeviceNames =
    {
        "WT901",
        "WitMotion"
    };
}
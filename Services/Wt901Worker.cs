using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace MonitorPapa.Api.Services;

public class Wt901Worker : BackgroundService
{
    private readonly MonitorStateStore _store;
    private readonly ILogger<Wt901Worker> _logger;

    private BluetoothLEAdvertisementWatcher? _watcher;
    private BluetoothLEDevice? _device;
    private GattCharacteristic? _notifyCharacteristic;

    private DateTime _lastData = DateTime.MinValue;
    private DateTime _lastLog = DateTime.MinValue;

    public Wt901Worker(
        MonitorStateStore store,
        ILogger<Wt901Worker> logger)
    {
        _store = store;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Wt901Worker BLE real iniciado");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndListenAsync(stoppingToken);

                while (!stoppingToken.IsCancellationRequested)
                {
                    if (_lastData != DateTime.MinValue &&
                        DateTime.Now.Subtract(_lastData).TotalSeconds > 30)
                    {
                        throw new Exception("WT901 sin datos por más de 10 segundos");
                    }

                    await Task.Delay(1000, stoppingToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error/reconexión WT901");
                _store.SetWt901Error(ex.Message);

                Cleanup();

                await Task.Delay(3000, stoppingToken);
            }
        }
    }

    private async Task ConnectAndListenAsync(CancellationToken token)
    {
        ulong address = await FindWt901Async(token);

        _logger.LogInformation("WT901 encontrado: {Address:X}", address);

        _device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);

        if (_device == null)
            throw new Exception("No se pudo abrir BluetoothLEDevice del WT901");

        _logger.LogInformation("Conectado a WT901: {Name}", _device.Name);

        await Task.Delay(1500, token);

        GattDeviceServicesResult? servicesResult = null;

        for (int i = 1; i <= 3; i++)
        {
            servicesResult = await _device.GetGattServicesForUuidAsync(
                Wt901BleConfig.ServiceUuid,
                BluetoothCacheMode.Uncached);

            if (servicesResult.Status == GattCommunicationStatus.Success &&
                servicesResult.Services.Count > 0)
            {
                break;
            }

            _logger.LogWarning(
                "Reintento servicios WT901 {Intento}/3. Status: {Status}",
                i,
                servicesResult.Status);

            await Task.Delay(1500, token);
        }

        if (servicesResult == null ||
            servicesResult.Status != GattCommunicationStatus.Success ||
            servicesResult.Services.Count == 0)
        {
            throw new Exception($"No se encontró servicio FFE5. Status: {servicesResult?.Status}");
        }

        var service = servicesResult.Services[0];

        var charsResult = await service.GetCharacteristicsForUuidAsync(
            Wt901BleConfig.NotifyCharacteristicUuid,
            BluetoothCacheMode.Uncached);

        if (charsResult.Status != GattCommunicationStatus.Success ||
            charsResult.Characteristics.Count == 0)
        {
            throw new Exception($"No se encontró característica Notify FFE4. Status: {charsResult.Status}");
        }

        _notifyCharacteristic = charsResult.Characteristics[0];
        _notifyCharacteristic.ValueChanged += NotifyCharacteristic_ValueChanged;

        var status = await _notifyCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Notify);

        if (status != GattCommunicationStatus.Success)
        {
            throw new Exception($"No se pudo activar Notify en WT901. Status: {status}");
        }

        _lastData = DateTime.Now;

        _logger.LogInformation("Notify activado correctamente en WT901");
    }

    private async Task<ulong> FindWt901Async(CancellationToken token)
    {
        var tcs = new TaskCompletionSource<ulong>();

        _watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };

        _watcher.Received += (_, args) =>
        {
            string name = args.Advertisement.LocalName ?? "";

            bool matchMac = Wt901BleConfig.Wt901Macs.Contains(args.BluetoothAddress);

            bool matchName = Wt901BleConfig.DeviceNames.Any(x =>
                name.Contains(x, StringComparison.OrdinalIgnoreCase));

            _logger.LogInformation(
                "BLE WT901 visto: {Name} | {Address:X} | RSSI {Rssi} | MatchMac={MatchMac} | MatchName={MatchName}",
                string.IsNullOrWhiteSpace(name) ? "(sin nombre)" : name,
                args.BluetoothAddress,
                args.RawSignalStrengthInDBm,
                matchMac,
                matchName);

            if (matchMac || matchName)
            {
                tcs.TrySetResult(args.BluetoothAddress);
            }
        };

        _watcher.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

        using var registration = timeoutCts.Token.Register(() =>
        {
            tcs.TrySetCanceled();
        });

        try
        {
            return await tcs.Task;
        }
        catch
        {
            throw new Exception("No se encontró WT901 por BLE");
        }
        finally
        {
            try { _watcher.Stop(); } catch { }
        }
    }

    private void NotifyCharacteristic_ValueChanged(
        GattCharacteristic sender,
        GattValueChangedEventArgs args)
    {
        try
        {
            byte[] data = args.CharacteristicValue.ToArray();

            if (data.Length >= 20 && data[0] == 0x55 && data[1] == 0x61)
            {
                short axRaw = BitConverter.ToInt16(data, 2);
                short ayRaw = BitConverter.ToInt16(data, 4);
                short azRaw = BitConverter.ToInt16(data, 6);

                short wxRaw = BitConverter.ToInt16(data, 8);
                short wyRaw = BitConverter.ToInt16(data, 10);
                short wzRaw = BitConverter.ToInt16(data, 12);

                short rollRaw = BitConverter.ToInt16(data, 14);
                short pitchRaw = BitConverter.ToInt16(data, 16);
                short yawRaw = BitConverter.ToInt16(data, 18);

                double roll = rollRaw / 32768.0 * 180.0;
                double pitch = pitchRaw / 32768.0 * 180.0;
                double yaw = yawRaw / 32768.0 * 180.0;

                _lastData = DateTime.Now;

                _store.UpdateWt901(pitch, roll, yaw);

                if (DateTime.Now.Subtract(_lastLog).TotalSeconds >= 2)
                {
                    _lastLog = DateTime.Now;

                    _logger.LogInformation(
                        "WT901 ANGULOS -> Pitch={Pitch:F2} Roll={Roll:F2} Yaw={Yaw:F2}",
                        pitch,
                        roll,
                        yaw);
                }

                return;
            }

            string hex = BitConverter.ToString(data);

            _lastData = DateTime.Now;

            if (DateTime.Now.Subtract(_lastLog).TotalSeconds >= 2)
            {
                _lastLog = DateTime.Now;
                //_logger.LogInformation("WT901 DATA: {Hex}", hex);
            }

            // En el siguiente paso decodificaremos Pitch/Roll/Yaw.
            // Por ahora solo validamos que llegan datos reales.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error leyendo datos WT901");
        }
    }

    private void Cleanup()
    {
        try
        {
            if (_notifyCharacteristic != null)
            {
                _notifyCharacteristic.ValueChanged -= NotifyCharacteristic_ValueChanged;

                try
                {
                    _notifyCharacteristic
                        .WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.None)
                        .AsTask()
                        .Wait(1500);
                }
                catch { }
            }

            _notifyCharacteristic = null;

            _device?.Dispose();
            _device = null;
        }
        catch
        {
        }
    }
}
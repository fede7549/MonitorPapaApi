using System;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace MonitorPapa.Api.Services;

public class RingWorker : BackgroundService
{
    private readonly MonitorStateStore _store;
    private readonly DeviceSelectionStore _selectionStore;
    private readonly ILogger<RingWorker> _logger;

    private BluetoothLEAdvertisementWatcher? _watcher;
    private BluetoothLEDevice? _device;
    private GattCharacteristic? _writeChar;
    private GattCharacteristic? _notifyChar;
    private GattCharacteristic? _batteryChar;

    private DateTime _lastData = DateTime.MinValue; // última comunicación BLE, aunque el paquete todavía no tenga SpO2 válido
    private DateTime _lastBatteryRead = DateTime.MinValue;
    private DateTime _lastLog = DateTime.MinValue;
    private int _validReadingCount;
    private TaskCompletionSource<bool>? _measurementCompleted;

    private const byte CmdSyncTime = 0x01;
    private const byte CmdDeviceInfo = 0x0C;
    private const byte CmdLocale = 0x21;
    private const byte CmdFindPhone = 0x23;
    private const byte CmdMeasurementPacket = 0x24;
    private const byte CmdRealtime = 0x25;
    private const byte CmdAppId = 0x48;
    private const byte CmdStatus = 0x52;

    private const int WatchdogSeconds = 45;
    private const int GreenWaitMs = 15000;
    private const int MeasurementTimeoutSeconds = 35;
    private const int DelayBetweenMeasurementsMs = 10000;

    private int _reconnectFailures = 0;
    private int _emptyMeasurementCycles = 0;

    public RingWorker(MonitorStateStore store, DeviceSelectionStore selectionStore, ILogger<RingWorker> logger)
    {
        _store = store;
        _selectionStore = selectionStore;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("RingWorker BLE iniciado en espera de habilitación");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_selectionStore.IsRingEnabled)
                {
                    Cleanup();
                    _lastData = DateTime.MinValue;
                    _store.SetRingDisabled();
                    await Task.Delay(1000, stoppingToken);
                    continue;
                }

                await ConnectAndListenAsync(stoppingToken);
                await InitSequenceAsync(stoppingToken);
                await PowerOnSequenceAsync(stoppingToken);
                _logger.LogInformation("Ring: esperando {Seconds}s con luz verde antes de pedir SpO2", GreenWaitMs / 1000);
                await Task.Delay(GreenWaitMs, stoppingToken);

                while (!stoppingToken.IsCancellationRequested && _selectionStore.IsRingEnabled)
                {
                    _measurementCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                    _store.SetRingMeasuring();
                    await Spo2SequenceAsync(stoppingToken);

                    // El anillo puede quedar enviando muchos 0x24 con SpO2=0 durante bastante rato
                    // mientras estabiliza la medición. Es comunicación real, no desconexión.
                    // Por eso se espera más tiempo y el watchdog usa última comunicación BLE, no última lectura válida.
                    var completedTask = await Task.WhenAny(_measurementCompleted.Task, Task.Delay(TimeSpan.FromSeconds(MeasurementTimeoutSeconds), stoppingToken));
                    if (completedTask != _measurementCompleted.Task)
                    {
                        _emptyMeasurementCycles++;

                        _logger.LogWarning(
                            "Ring: medición sin resultado clínico válido dentro de {Seconds}s. Ciclos vacíos={Cycles}",
                            MeasurementTimeoutSeconds,
                            _emptyMeasurementCycles);

                        if (_emptyMeasurementCycles >= 2)
                            throw new Exception("Ring conectado pero sin datos clínicos válidos por 2 ciclos");
                    }

                    if (_lastData != DateTime.MinValue && DateTime.Now.Subtract(_lastData).TotalSeconds > WatchdogSeconds)
                        throw new Exception($"Ring sin comunicación BLE por más de {WatchdogSeconds} segundos");

                    if (_batteryChar != null && DateTime.Now.Subtract(_lastBatteryRead).TotalSeconds >= 60)
                        await ReadBatteryAsync(stoppingToken);

                    await Task.Delay(DelayBetweenMeasurementsMs, stoppingToken);
                }

                Cleanup();
                _store.SetRingDisabled();
            }
            catch (TaskCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error/reconexión ring");

                _store.SetRingError(ex.Message);

                Cleanup();

                _reconnectFailures++;

                int delay = 3000;

                bool gattError =
                    ex.Message.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("Unreachable", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("sin comunicación BLE", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("sin datos", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("No se pudieron leer servicios", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("No se pudieron leer características", StringComparison.OrdinalIgnoreCase);

                if (gattError)
                {
                    delay = _reconnectFailures switch
                    {
                        1 => 5000,
                        2 => 10000,
                        _ => 15000
                    };

                    _logger.LogWarning(
                        "Ring BLE/GATT bloqueado ({Error}). Reintento #{Intento} en {Delay} segundos.",
                        ex.Message,
                        _reconnectFailures,
                        delay / 1000);
                }
                else
                {
                    _logger.LogWarning(
                        "Error de conexión del ring. Reintento en {Delay} segundos.",
                        delay / 1000);
                }

                await Task.Delay(delay, stoppingToken);
            }
        }
    }

    private async Task ConnectAndListenAsync(CancellationToken token)
    {
        DeviceInformation info = await FindRingAsync(token);

        _logger.LogInformation("Ring encontrado: {Name} | {Id}", info.Name, info.Id);
        _device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(token);

        if (_device == null)
            throw new Exception("No se pudo abrir BluetoothLEDevice del ring con FromIdAsync");

        _logger.LogInformation("Conectado a ring: {Name}", _device.Name);

        var servicesResult = await _device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if (servicesResult.Status != GattCommunicationStatus.Success)
            throw new Exception($"No se pudieron leer servicios del ring. Status: {servicesResult.Status}");

        foreach (var service in servicesResult.Services)
            _logger.LogInformation("Ring SERVICE {Uuid}", service.Uuid);

        var mainService = servicesResult.Services.FirstOrDefault(s => s.Uuid == RingBleConfig.ServiceUuid);
        if (mainService == null)
            throw new Exception("No se encontró servicio 56FF del ring");

        // IMPORTANTE:
        // El prototipo WinForms funcional NO usa GetCharacteristicsForUuidAsync; enumera todas
        // las características del servicio 56FF con GetCharacteristicsAsync y luego filtra por UUID.
        // En algunas sesiones Windows devuelve AccessDenied al consultar directamente 33F3/33F4
        // aunque GetCharacteristicsAsync sí permite verlas y usarlas.
        var allCharsResult = await mainService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if (allCharsResult.Status != GattCommunicationStatus.Success)
            throw new Exception($"No se pudieron leer características del servicio 56FF. Status: {allCharsResult.Status}");

        foreach (var c in allCharsResult.Characteristics)
            _logger.LogInformation("Ring CHAR {Uuid} props={Props}", c.Uuid, c.CharacteristicProperties);

        _writeChar = allCharsResult.Characteristics.FirstOrDefault(c => c.Uuid == RingBleConfig.WriteCharacteristicUuid);
        _notifyChar = allCharsResult.Characteristics.FirstOrDefault(c => c.Uuid == RingBleConfig.NotifyCharacteristicUuid);

        if (_writeChar == null || _notifyChar == null)
            throw new Exception("No se encontró 33F3 write o 33F4 notify del ring al enumerar características como el prototipo WinForms");
        _notifyChar.ValueChanged += NotifyCharOnValueChanged;

        var cccd = await _notifyChar.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(token);
        if (cccd != GattCommunicationStatus.Success)
            throw new Exception($"No se pudo activar Notify en ring. Status: {cccd}");

        _batteryChar = await TryGetBatteryCharacteristicAsync(servicesResult.Services, token);
        if (_batteryChar != null)
        {
            _logger.LogInformation("Ring: característica estándar de batería encontrada (180F/2A19). Leyendo batería inicial...");
            await ReadBatteryAsync(token);
        }
        else
        {
            _logger.LogWarning("Ring: no se encontró característica estándar de batería 180F/2A19");
        }

        _lastData = DateTime.Now;
        _validReadingCount = 0;
        _store.SetRingConnected();
        _reconnectFailures = 0;
    }

    private async Task<GattCharacteristic?> TryGetBatteryCharacteristicAsync(IReadOnlyList<GattDeviceService> services, CancellationToken token)
    {
        var batteryService = services.FirstOrDefault(s => s.Uuid == RingBleConfig.BatteryServiceUuid);
        if (batteryService == null)
        {
            _logger.LogWarning("Ring: servicio Battery 180F no encontrado");
            return null;
        }

        var chars = await batteryService.GetCharacteristicsForUuidAsync(
            RingBleConfig.BatteryLevelCharacteristicUuid,
            BluetoothCacheMode.Uncached).AsTask(token);

        if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0)
        {
            _logger.LogWarning(
                "Ring: no se pudo obtener BatteryLevel 2A19. Status={Status} Count={Count}",
                chars.Status,
                chars.Characteristics.Count);
            return null;
        }

        return chars.Characteristics[0];
    }

    private async Task<DeviceInformation> FindRingAsync(CancellationToken token)
    {
        _logger.LogInformation("Ring: escaneando con DeviceInformation igual que el prototipo WinForms...");

        var selector = BluetoothLEDevice.GetDeviceSelector();
        var devices = await DeviceInformation.FindAllAsync(selector).AsTask(token);

        foreach (var dev in devices.OrderByDescending(d => d.Name == "SMART_RING").ThenBy(d => d.Name))
        {
            var name = string.IsNullOrWhiteSpace(dev.Name) ? "(sin nombre)" : dev.Name;
            var id = dev.Id ?? string.Empty;
            var idLower = id.ToLowerInvariant();

            bool matchName = RingBleConfig.DeviceNames.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
            bool matchId = RingBleConfig.DeviceIdFragments.Any(x =>
            {
                var raw = x.ToLowerInvariant();
                var withoutColon = raw.Replace(":", "");
                return idLower.Contains(raw) || idLower.Contains(withoutColon);
            });

            _logger.LogInformation("Ring BLE visto: {Name} | MatchName={MatchName} | MatchId={MatchId} | Id={Id}", name, matchName, matchId, id);

            if (matchName || matchId)
                return dev;
        }

        throw new Exception("No se encontró SMART_RING por BLE usando DeviceInformation");
    }

    private async Task InitSequenceAsync(CancellationToken token)
    {
        _logger.LogInformation("Ring: INIT");
        await SendCommandAsync(CmdSyncTime, BuildSyncTimePayload(), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdAppId, BuildFixedAsciiPayload("Hedc7bfb7-b8b5-4dfa", 19), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdStatus, new byte[] { 0, 0, 0, 0, 1 }, token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdLocale, BuildFixedAsciiPayload("es-CL", 19), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdDeviceInfo, null, token);
    }

    private async Task PowerOnSequenceAsync(CancellationToken token)
    {
        _logger.LogInformation("Ring: POWER ON / WAKE");
        await SendCommandAsync(CmdSyncTime, BuildSyncTimePayload(), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdLocale, BuildFixedAsciiPayload("es-CL", 19), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdFindPhone, new byte[] { 0x02 }, token);
        await Task.Delay(800, token);
        await SendCommandAsync(CmdFindPhone, new byte[] { 0x00 }, token);
        await Task.Delay(800, token);
        await SendCommandAsync(CmdFindPhone, new byte[] { 0x02 }, token);
        await Task.Delay(800, token);
        await SendCommandAsync(CmdFindPhone, new byte[] { 0x00 }, token);
        await Task.Delay(800, token);
        await SendCommandAsync(0x04, new byte[] { 0x05 }, token);
        await Task.Delay(800, token);
        await SendCommandAsync(0x04, new byte[] { 0x05 }, token);
    }

    private async Task Spo2SequenceAsync(CancellationToken token)
    {
        _logger.LogInformation("Ring: SPO2 SEQUENCE / debería encender LEDs rojos");
        await SendCommandAsync(CmdSyncTime, BuildSyncTimePayload(), token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdAppId, BuildFixedAsciiPayload("Hedc7bfb7-b8b5-4dfa", 19), token);
        await Task.Delay(300, token);
        await SendCommandAsync(0x10, new byte[] { 0x06 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(CmdStatus, new byte[] { 0, 0, 0, 0, 1 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(CmdLocale, BuildFixedAsciiPayload("es-CL", 19), token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x16, new byte[] { 0x06 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x39, new byte[] { 0x06 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(CmdStatus, new byte[] { 0, 0, 0, 0, 2 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x40, new byte[] { 0x06 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(CmdStatus, new byte[] { 0, 0, 0, 0, 1 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x55, new byte[] { 0x06 }, token);
        await Task.Delay(250, token);
        // Igual que el prototipo WinForms: esta llamada deja el anillo despierto antes de CmdRealtime 0x25.
        await SendCommandAsync(CmdFindPhone, new byte[] { 0x02 }, token);
        await Task.Delay(300, token);
        await SendCommandAsync(CmdRealtime, new byte[] { 0x06 }, token);
        await Task.Delay(700, token);
        await SendCommandAsync(0x10, new byte[] { 0x05 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x16, new byte[] { 0x05 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x39, new byte[] { 0x05 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x40, new byte[] { 0x05 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x55, new byte[] { 0x05 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(CmdRealtime, new byte[] { 0x05 }, token);
        await Task.Delay(700, token);
        await SendCommandAsync(0x10, new byte[] { 0x04 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x16, new byte[] { 0x04 }, token);
        await Task.Delay(250, token);
        await SendCommandAsync(0x39, new byte[] { 0x04 }, token);
    }

    private async Task ReadBatteryAsync(CancellationToken token)
    {
        if (_batteryChar == null)
            return;

        try
        {
            var result = await _batteryChar.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
            if (result.Status != GattCommunicationStatus.Success)
            {
                _logger.LogWarning("Ring: no se pudo leer batería estándar 180F/2A19. Status={Status}", result.Status);
                return;
            }

            var bytes = result.Value.ToArray();
            if (bytes.Length < 1)
            {
                _logger.LogWarning("Ring: batería estándar 180F/2A19 respondió sin bytes");
                return;
            }

            int battery = bytes[0];

            if (battery < 0 || battery > 100)
            {
                _logger.LogWarning("Ring: batería estándar fuera de rango. Raw={Raw} Hex={Hex}", battery, ToHex(bytes));
                return;
            }

            _lastBatteryRead = DateTime.Now;
            _store.UpdateRingBattery(battery);

            _logger.LogInformation(
                "Ring batería estándar 180F/2A19 = {Battery}% | Hex={Hex}",
                battery,
                ToHex(bytes));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ring: error leyendo batería estándar 180F/2A19");
        }
    }

    private async Task SendCommandAsync(byte cmd, byte[]? payload, CancellationToken token)
    {
        if (_writeChar == null)
            throw new Exception($"No se puede enviar comando ring 0x{cmd:X2}: característica Write no inicializada");

        var packet = new byte[20];
        packet[0] = cmd;
        if (payload != null)
            Array.Copy(payload, 0, packet, 1, Math.Min(payload.Length, 19));

        using var writer = new DataWriter();
        writer.WriteBytes(packet);

        // IMPORTANTE: el prototipo WinForms funcional usa WriteWithResponse.
        // Algunos anillos exponen WriteWithoutResponse, pero si se usa aquí pueden encender verde
        // y no ejecutar bien la secuencia SpO2 que dispara los LEDs rojos.
        var status = await _writeChar.WriteValueAsync(writer.DetachBuffer(), GattWriteOption.WriteWithResponse).AsTask(token);
        _logger.LogInformation("Ring TX 0x{Cmd:X2}: {Hex} => {Status}", cmd, ToHex(packet), status);
        if (status != GattCommunicationStatus.Success)
            throw new Exception($"Falló comando ring 0x{cmd:X2}. Status: {status}");
    }

    private void NotifyCharOnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] data = args.CharacteristicValue.ToArray();
            if (data.Length == 0)
                return;

            _lastData = DateTime.Now;
            _logger.LogInformation("Ring RX 0x{Cmd:X2}: {Hex}", data[0], ToHex(data));

            switch (data[0])
            {
                case CmdDeviceInfo:
                    if (data.Length >= 9)
                    {
                        var mac = string.Join(":", data.Skip(3).Take(6).Reverse().Select(b => b.ToString("X2")));
                        _store.UpdateRingMac(mac);
                    }
                    break;

                case 0x0B:
                    // No usar 0x0B para batería del anillo.
                    // En este modelo la batería confiable viene del servicio estándar BLE 180F/2A19.
                    // 0x0B puede entregar datos propietarios o valores no comparables y puede sobrescribir el porcentaje real.
                    _logger.LogDebug("Ring RX 0x0B ignorado para batería. Hex={Hex}", ToHex(data));
                    break;

                case CmdMeasurementPacket:
                    ParseMeasurementPacket24(data);
                    break;

                case 0x28:
                    _store.SetRingConnected();
                    _measurementCompleted?.TrySetResult(true);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parseando datos ring");
        }
    }

    private void ParseMeasurementPacket24(byte[] data)
    {
        if (data.Length < 9)
            return;

        byte estado = data[1];

        // Según los paquetes RX 0x24:
        // data[3] = pulso probable
        // data[4] = SpO2
        // data[8] = métrica/quality, NO pulso
        byte pulse = data[3];
        byte spo2 = data[4];
        byte metric = data[8];

        _lastData = DateTime.Now;
        _store.TouchRingCommunication(estado, metric);

        if (spo2 < 70 || spo2 > 100 || pulse < 30 || pulse > 220)
        {
            if (DateTime.Now.Subtract(_lastLog).TotalSeconds >= 10)
            {
                _lastLog = DateTime.Now;
                _logger.LogInformation(
                    "Ring midiendo todavía: Estado=0x{Estado:X2} SpO2Raw={Spo2} PulsoRaw={Pulso} Metric={Metric}",
                    estado,
                    spo2,
                    pulse,
                    metric);
            }

            return;
        }

        _lastData = DateTime.Now;
        _validReadingCount++;
        _emptyMeasurementCycles = 0;

        _store.UpdateRingMeasurement(spo2, pulse, estado, metric);
        _measurementCompleted?.TrySetResult(true);

        if (_validReadingCount % 10 == 0 && _batteryChar != null)
            _ = Task.Run(async () => await ReadBatteryAsync(CancellationToken.None));

        if (DateTime.Now.Subtract(_lastLog).TotalSeconds >= 10)
        {
            _lastLog = DateTime.Now;
            _logger.LogInformation(
                "Ring SpO2={Spo2}% Pulso={Pulso} Metric={Metric} Lecturas={Lecturas}",
                spo2,
                pulse,
                metric,
                _validReadingCount);
        }
    }

    private void Cleanup()
    {
        try
        {
            if (_notifyChar != null)
            {
                _notifyChar.ValueChanged -= NotifyCharOnValueChanged;

                try
                {
                    _notifyChar
                        .WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.None)
                        .AsTask()
                        .Wait(2000);
                }
                catch { }

                Thread.Sleep(500);
            }

            _notifyChar = null;
            _writeChar = null;
            _batteryChar = null;

            _device?.Dispose();
            _device = null;

            Thread.Sleep(1500);
        }
        catch { }
    }

    private static byte[] BuildSyncTimePayload()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var ts = BitConverter.GetBytes((uint)now);
        return new byte[] { ts[0], ts[1], ts[2], ts[3], 0xFC };
    }

    private static byte[] BuildFixedAsciiPayload(string value, int maxPayloadBytes)
    {
        var bytes = new byte[maxPayloadBytes];
        var ascii = Encoding.ASCII.GetBytes(value);
        Array.Copy(ascii, 0, bytes, 0, Math.Min(ascii.Length, bytes.Length));
        return bytes;
    }

    private static string ToHex(byte[] data)
    {
        return BitConverter.ToString(data).Replace("-", " ");
    }

    private static string FormatBluetoothAddress(ulong address)
    {
        var bytes = BitConverter.GetBytes(address).Take(6).Reverse().Select(b => b.ToString("x2"));
        return string.Join(":", bytes);
    }
}

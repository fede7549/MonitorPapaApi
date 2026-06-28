using MonitorPapa.Api.Models;

namespace MonitorPapa.Api.Services;

public class MonitorStateStore
{
    private readonly object _lock = new();
    private readonly MonitorState _state = new();
    private readonly DeviceSelectionStore _selectionStore;

    public MonitorStateStore(DeviceSelectionStore selectionStore)
    {
        _selectionStore = selectionStore;
    }

    public MonitorState GetSnapshot()
    {
        lock (_lock)
        {
            return new MonitorState
            {
                Timestamp = DateTime.Now,
                Dispositivos = _selectionStore.GetSnapshot(),
                Oximetro = new OximetroState
                {
                    Conectado = _state.Oximetro.Conectado,
                    Estado = _state.Oximetro.Estado,
                    Spo2 = _state.Oximetro.Spo2,
                    Pulso = _state.Oximetro.Pulso,
                    UltimaLectura = _state.Oximetro.UltimaLectura,
                    Error = _state.Oximetro.Error
                },
                Wt901 = new Wt901State
                {
                    Conectado = _state.Wt901.Conectado,
                    Estado = _state.Wt901.Estado,
                    Posicion = _state.Wt901.Posicion,
                    Pitch = _state.Wt901.Pitch,
                    Roll = _state.Wt901.Roll,
                    Yaw = _state.Wt901.Yaw,
                    BatteryRaw = _state.Wt901.BatteryRaw,
                    UltimaLecturaBateria = _state.Wt901.UltimaLecturaBateria,
                    UltimaLectura = _state.Wt901.UltimaLectura,
                    Error = _state.Wt901.Error
                },
                Ring = new RingState
                {
                    Conectado = _state.Ring.Conectado,
                    Estado = _state.Ring.Estado,
                    Spo2 = _state.Ring.Spo2,
                    Pulso = _state.Ring.Pulso,
                    Bateria = _state.Ring.Bateria,
                    LecturasValidas = _state.Ring.LecturasValidas,
                    EstadoMedicion = _state.Ring.EstadoMedicion,
                    MetricaRaw = _state.Ring.MetricaRaw,
                    UltimaLectura = _state.Ring.UltimaLectura,
                    UltimaComunicacion = _state.Ring.UltimaComunicacion,
                    UltimaLecturaBateria = _state.Ring.UltimaLecturaBateria,
                    EnMedicion = _state.Ring.EnMedicion,
                    Mac = _state.Ring.Mac,
                    Error = _state.Ring.Error
                }
            };
        }
    }

    public void UpdateOximetro(int spo2, int pulso)
    {
        lock (_lock)
        {
            _state.Oximetro.Conectado = true;
            _state.Oximetro.Spo2 = spo2;
            _state.Oximetro.Pulso = pulso;
            _state.Oximetro.UltimaLectura = DateTime.Now;
            _state.Oximetro.Error = null;
            _state.Oximetro.Estado = ClasificarSpo2(spo2);
        }
    }

    public void UpdateRingMeasurement(int spo2, int pulso, byte estado, byte metricaRaw)
    {
        lock (_lock)
        {
            _state.Ring.Conectado = true;
            _state.Ring.Spo2 = spo2;
            _state.Ring.Pulso = pulso;
            _state.Ring.EstadoMedicion = estado;
            _state.Ring.MetricaRaw = metricaRaw;
            _state.Ring.LecturasValidas++;
            _state.Ring.UltimaLectura = DateTime.Now;
            _state.Ring.UltimaComunicacion = DateTime.Now;
            _state.Ring.EnMedicion = false;
            _state.Ring.Error = null;
            _state.Ring.Estado = ClasificarSpo2(spo2);
        }
    }

    public void UpdateRingBattery(int bateria)
    {
        lock (_lock)
        {
            _state.Ring.Conectado = true;
            _state.Ring.Bateria = bateria;
            _state.Ring.UltimaLecturaBateria = DateTime.Now;
            _state.Ring.UltimaComunicacion = DateTime.Now;
            _state.Ring.Error = null;
        }
    }

    public void UpdateRingMac(string mac)
    {
        lock (_lock)
        {
            _state.Ring.Mac = mac;
        }
    }

    public void SetRingConnected()
    {
        lock (_lock)
        {
            _state.Ring.Conectado = true;
            _state.Ring.Estado = "CONECTADO";
            _state.Ring.UltimaComunicacion = DateTime.Now;
            _state.Ring.EnMedicion = false;
            _state.Ring.Error = null;
        }
    }

    public void SetRingMeasuring()
    {
        lock (_lock)
        {
            _state.Ring.Conectado = true;
            _state.Ring.Estado = "MIDIENDO";
            _state.Ring.EnMedicion = true;
            _state.Ring.UltimaComunicacion = DateTime.Now;
            _state.Ring.Error = null;
        }
    }

    public void TouchRingCommunication(byte? estadoMedicion = null, byte? metricaRaw = null)
    {
        lock (_lock)
        {
            _state.Ring.Conectado = true;
            _state.Ring.UltimaComunicacion = DateTime.Now;
            _state.Ring.EnMedicion = true;
            if (_state.Ring.Spo2 == null)
                _state.Ring.Estado = "MIDIENDO";
            if (estadoMedicion.HasValue)
                _state.Ring.EstadoMedicion = estadoMedicion.Value;
            if (metricaRaw.HasValue)
                _state.Ring.MetricaRaw = metricaRaw.Value;
            _state.Ring.Error = null;
        }
    }

    public void SetRingError(string error)
    {
        lock (_lock)
        {
            _state.Ring.Conectado = false;
            _state.Ring.Estado = "RECONECTANDO";
            _state.Ring.EnMedicion = false;
            _state.Ring.Error = error;
        }
    }

    public void SetRingDisabled()
    {
        lock (_lock)
        {
            _state.Ring.Conectado = false;
            _state.Ring.Estado = "DESHABILITADO";
            _state.Ring.EnMedicion = false;
            _state.Ring.Error = null;
        }
    }

    public void UpdateWt901(double pitch, double roll, double yaw)
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = true;
            _state.Wt901.Pitch = pitch;
            _state.Wt901.Roll = roll;
            _state.Wt901.Yaw = yaw;
            _state.Wt901.UltimaLectura = DateTime.Now;
            _state.Wt901.Error = null;
            _state.Wt901.Posicion = CalcularPosicion(pitch, roll);
            _state.Wt901.Estado = "OK";
        }
    }

    public void UpdateWt901BatteryRaw(ushort batteryRaw)
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = true;
            _state.Wt901.BatteryRaw = batteryRaw;
            _state.Wt901.UltimaLecturaBateria = DateTime.Now;
            _state.Wt901.Error = null;
        }
    }

    public void SetOximetroError(string error)
    {
        lock (_lock)
        {
            _state.Oximetro.Conectado = false;
            _state.Oximetro.Estado = "RECONECTANDO";
            _state.Oximetro.Error = error;
        }
    }

    public void SetOximetroDisabled()
    {
        lock (_lock)
        {
            _state.Oximetro.Conectado = false;
            _state.Oximetro.Estado = "DESHABILITADO";
            _state.Oximetro.Error = null;
        }
    }

    public void SetWt901Error(string error)
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = false;
            _state.Wt901.Estado = "RECONECTANDO";
            _state.Wt901.Error = error;
        }
    }

    public void SetWt901Disabled()
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = false;
            _state.Wt901.Estado = "DESHABILITADO";
            _state.Wt901.Error = null;
        }
    }

    private static string ClasificarSpo2(int spo2) => spo2 switch
    {
        >= 94 => "OK",
        >= 90 => "PRECAUCION",
        >= 85 => "ALERTA",
        _ => "CRITICO"
    };

    private static string CalcularPosicion(double pitch, double roll)
    {
        if (roll >= 55 && roll <= 125 && pitch > -45 && pitch < 45) return "DE_PIE_O_SENTADO";
        if (roll > -25 && roll < 25 && pitch > -45 && pitch < 45) return "BOCA_ARRIBA";
        if (pitch >= 45 && pitch < 65) return "LEVEMENTE_IZQUIERDA";
        if (pitch <= -45 && pitch > -65) return "LEVEMENTE_DERECHA";
        if (pitch >= 65) return "LATERAL_IZQUIERDO";
        if (pitch <= -65) return "LATERAL_DERECHO";
        if (roll <= -70 && roll >= -120 && pitch > -45 && pitch < 45) return "CABEZA_ABAJO";
        return "INDETERMINADO";
    }
}
